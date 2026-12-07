using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Relations;
using DevWeave.Application.Security;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;

namespace DevWeave.Application.Planning;

/// <summary>A relationship with its two items, so it can be read as a sentence.</summary>
public sealed record RelationshipView(Relationship Relationship, KnowledgeItem Source, KnowledgeItem Target);

/// <summary>A proposed relation with its two items and the relationship it would replace, if any.</summary>
public sealed record RelationProposalView(RelationProposal Proposal, KnowledgeItem Source, KnowledgeItem Target, Relationship? Replaces);

/// <summary>The relations an agent may read, and what became of the ones it proposed.</summary>
public sealed record ProjectRelations(
    IReadOnlyList<RelationshipView> Relations,
    bool Truncated,
    IReadOnlyList<RelationProposalView> OwnProposals);

/// <summary>
/// What one reader may read of a project. <see cref="Withheld"/> holds what the person asking may read but the limit they
/// asked about leaves out; it is empty for an agent.
/// </summary>
internal sealed record ReadableProject(
    IReadOnlyDictionary<KnowledgeItemId, KnowledgeItem> Items,
    IReadOnlySet<KnowledgeItemId> Withheld);

public sealed partial class PlanDesignService
{
    public const int MaxRelationsListed = 300;
    public const int MaxRelationsProposed = 50;

    /// <summary>
    /// The project's active relationships between items the caller is cleared to read, narrowed to one item or one
    /// relation if asked, with the caller's own proposals so it learns what was accepted or rejected and why.
    /// </summary>
    public async Task<ProjectRelations> ListRelationsAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId? itemId, string? relationTypeCode, CancellationToken ct = default)
    {
        var (_, ceiling) = await AuthorizeAsync(tenant, project, actor, write: false, review: false, ct);
        var visible = await VisibleItemsAsync(tenant, project, ceiling, ct);
        if (itemId is not null && !visible.ContainsKey(itemId))
            throw new NotFoundException("Knowledge item was not found in this project.");

        bool Wanted(KnowledgeItemId source, KnowledgeItemId target, string code) =>
            visible.ContainsKey(source) && visible.ContainsKey(target) &&
            (itemId is null || source == itemId || target == itemId) &&
            (relationTypeCode is null || string.Equals(code, relationTypeCode, StringComparison.Ordinal));

        var all = await relationships.ListByProjectAsync(tenant, project, ct);
        var found = all
            .Where(edge => edge.Status == RelationshipStatus.Active && Wanted(edge.SourceItemId, edge.TargetItemId, edge.RelationTypeCode))
            .Select(edge => new RelationshipView(edge, visible[edge.SourceItemId], visible[edge.TargetItemId]))
            .OrderBy(view => view.Source.Key, StringComparer.Ordinal)
            .ThenBy(view => view.Relationship.RelationTypeCode, StringComparer.Ordinal)
            .ThenBy(view => view.Target.Key, StringComparer.Ordinal)
            .ToArray();
        var own = (await plans.ListRelationProposalsAsync(tenant, project, ct))
            .Where(proposal => proposal.ProposedBy == actor && Wanted(proposal.SourceItemId, proposal.TargetItemId, proposal.RelationTypeCode));
        return new ProjectRelations(found.Take(MaxRelationsListed).ToArray(), found.Length > MaxRelationsListed, View(own, visible, all));
    }

    /// <summary>
    /// The items the caller may read, up to <paramref name="limit"/> when one is given. A person uses the limit to see what
    /// an agent with that limit sees.
    /// </summary>
    internal async Task<ReadableProject> ReadableAsync(TenantId tenant, ProjectId project, PrincipalId actor, Classification? limit,
        CancellationToken ct)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: false, review: false, ct);
        if (principal.Type == PrincipalType.Human && await RoleInAsync(tenant, project, actor, ct) is { } role)
            ceiling = ClassificationAccess.CeilingFor(role);
        var own = await VisibleItemsAsync(tenant, project, ceiling, ct);
        if (limit is null || limit >= ceiling)
            return new ReadableProject(own, new HashSet<KnowledgeItemId>());
        var limited = await VisibleItemsAsync(tenant, project, limit.Value, ct);
        return new ReadableProject(limited, principal.Type == PrincipalType.Human
            ? own.Keys.Where(id => !limited.ContainsKey(id)).ToHashSet()
            : new HashSet<KnowledgeItemId>());
    }

    /// <summary>Every proposed relation between items the person may read, decided or not.</summary>
    public async Task<IReadOnlyList<RelationProposalView>> ListRelationProposalsAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: false, review: false, ct);
        var proposals = await plans.ListRelationProposalsAsync(tenant, project, ct);
        if (principal.Type != PrincipalType.Human)
            proposals = proposals.Where(proposal => proposal.ProposedBy == actor).ToArray();
        else if (await RoleInAsync(tenant, project, actor, ct) is { } role)
            ceiling = ClassificationAccess.CeilingFor(role);
        return View(proposals, await VisibleItemsAsync(tenant, project, ceiling, ct), await relationships.ListByProjectAsync(tenant, project, ct));
    }

    /// <summary>
    /// Files proposals for relations between existing items, all of them or none. Each passes the same rules as a
    /// relationship a person creates, so whatever is filed can be accepted. Nothing in the design changes; a person
    /// decides about each one.
    /// </summary>
    public async Task<IReadOnlyList<RelationProposalView>> ProposeRelationsAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        IReadOnlyList<RelationshipDraft> drafts, CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: true, review: false, ct);
        if (drafts.Count is 0 or > MaxRelationsProposed)
            throw new ArgumentException($"Propose between 1 and {MaxRelationsProposed} relations in one call.");

        var visible = await VisibleItemsAsync(tenant, project, ceiling, ct);
        var waiting = (await plans.ListRelationProposalsAsync(tenant, project, ct))
            .Where(proposal => proposal.Status == PlanProposalStatus.Proposed)
            .ToList();
        var filed = new List<RelationProposalView>();
        for (var index = 0; index < drafts.Count; index++)
        {
            try
            {
                var view = await CheckProposalAsync(tenant, project, actor, drafts[index], visible, waiting, ct);
                waiting.Add(view.Proposal);
                filed.Add(view);
            }
            catch (Exception ex) when (drafts.Count > 1 && Located(index, ex) is { } located)
            {
                throw located;
            }
        }

        foreach (var view in filed)
        {
            await plans.AddRelationProposalAsync(view.Proposal, ct);
            await audit.AddAsync(
                AuditRecord.Record(tenant, actor, "plan.relation-proposal.created", "RelationProposal", view.Proposal.Id.Value.ToString(),
                    JsonSerializer.Serialize(new
                    {
                        projectId = project.Value,
                        sourceItemId = view.Source.Id.Value,
                        targetItemId = view.Target.Id.Value,
                        relationType = view.Proposal.RelationTypeCode,
                        replaces = view.Replaces?.Id.Value,
                        proposedBy = principal.Type.ToString(),
                    }), correlationId: null), ct);
        }
        await uow.SaveChangesAsync(ct);
        return filed;
    }

    /// <summary>
    /// A reviewer's decision. Accepting creates the relationship, and ends the one it replaces, in one transaction;
    /// rejecting records why. The rules are checked again, because the design may have moved on since it was proposed.
    /// </summary>
    public async Task<(RelationProposal Proposal, Relationship? Relationship)> DecideRelationAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, RelationProposalId proposalId, bool accept, string? note, CancellationToken ct = default)
    {
        await AuthorizeAsync(tenant, project, actor, write: true, review: true, ct);
        var proposal = await plans.GetRelationProposalAsync(tenant, project, proposalId, ct)
            ?? throw new NotFoundException("Relation proposal was not found in this project.");
        if (proposal.Status != PlanProposalStatus.Proposed)
            throw new ConflictException("Proposal has already been decided.");
        if (proposal.ProposedBy == actor)
            throw new ConflictException("A proposer cannot review its own relation proposal.");
        if (!accept)
        {
            proposal.Decide(actor, null, note);
            await uow.SaveChangesAsync(ct);
            return (proposal, null);
        }

        Relationship? created = null;
        await transactions.ExecuteAsync(async innerCt =>
        {
            created = await createRelationship.ExecuteAsync(tenant, project, proposal.SourceItemId, proposal.TargetItemId,
                proposal.RelationTypeCode, actor, innerCt, proposal.Rationale, details: proposal.Details,
                replaces: proposal.ReplacesRelationshipId);
            proposal.Decide(actor, created.Id, note);
            await uow.SaveChangesAsync(innerCt);
        }, ct);
        return (proposal, created);
    }

    private async Task<RelationProposalView> CheckProposalAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        RelationshipDraft draft, Dictionary<KnowledgeItemId, KnowledgeItem> visible, List<RelationProposal> waiting, CancellationToken ct)
    {
        if (!visible.ContainsKey(draft.SourceItemId))
            throw new NotFoundException($"Source item '{draft.SourceItemId.Value}' was not found in this project.");
        if (!visible.ContainsKey(draft.TargetItemId))
            throw new NotFoundException($"Target item '{draft.TargetItemId.Value}' was not found in this project.");

        var accepted = await relationshipRules.CheckAsync(tenant, project, draft, ct);
        var proposal = RelationProposal.Propose(tenant, project, draft.SourceItemId, draft.TargetItemId, draft.RelationTypeCode,
            draft.Rationale ?? "", accepted.Details, draft.Replaces, actor);
        if (proposal.ReplacesRelationshipId is not null && waiting.Any(other => other.ReplacesRelationshipId == proposal.ReplacesRelationshipId))
            throw new ConflictException("Another proposal to change that relationship is already waiting for a decision.");
        if (waiting.Any(other => SaysTheSame(other, proposal)))
            throw new ConflictException(
                $"{accepted.Source.Key} {RelationPhrases.Phrase(proposal.RelationTypeCode)} {accepted.Target.Key} is already proposed and waiting for a decision.");
        return new RelationProposalView(proposal, accepted.Source, accepted.Target, accepted.Replaced);
    }

    private static bool SaysTheSame(RelationProposal left, RelationProposal right)
    {
        if (left.RelationTypeCode != right.RelationTypeCode)
            return false;
        var sameItems = (left.SourceItemId == right.SourceItemId && left.TargetItemId == right.TargetItemId) ||
                        (RelationCatalogue.Find(left.RelationTypeCode) is { Direction: RelationDirection.Bidirectional } &&
                         left.SourceItemId == right.TargetItemId && left.TargetItemId == right.SourceItemId);
        return sameItems && (!RelationshipRules.CanRepeat(left.RelationTypeCode) || RelationshipRules.SameDetails(left.Details, right.Details));
    }

    /// <summary>The same refusal, saying which of several relations it is about. Null for a failure that is not a refusal.</summary>
    private static Exception? Located(int index, Exception ex)
    {
        var at = $"relations[{index}]";
        return ex switch
        {
            NotFoundException => new NotFoundException($"{at}: {ex.Message}"),
            ConflictException => new ConflictException($"{at}: {ex.Message}"),
            RelationTypeMismatchException mismatch => new RelationTypeMismatchException(mismatch.Code, $"{at}: {ex.Message}"),
            PayloadValidationException invalid => new PayloadValidationException(
                invalid.Issues.Select(issue => new SchemaValidationIssue($"{at}.{issue.Path}", issue.Message)).ToList()),
            ProhibitedContentException prohibited => new ProhibitedContentException($"{at}: {ex.Message}", prohibited.Reasons),
            ArgumentException => new ArgumentException($"{at}: {ex.Message}"),
            _ => null,
        };
    }

    private static IReadOnlyList<RelationProposalView> View(IEnumerable<RelationProposal> proposals,
        Dictionary<KnowledgeItemId, KnowledgeItem> visible, IReadOnlyList<Relationship> all) =>
        proposals
            .Where(proposal => visible.ContainsKey(proposal.SourceItemId) && visible.ContainsKey(proposal.TargetItemId))
            .Select(proposal => new RelationProposalView(proposal, visible[proposal.SourceItemId], visible[proposal.TargetItemId],
                proposal.ReplacesRelationshipId is { } replaced ? all.FirstOrDefault(edge => edge.Id == replaced) : null))
            .ToArray();

    private async Task<ProjectRole?> RoleInAsync(TenantId tenant, ProjectId project, PrincipalId actor, CancellationToken ct) =>
        (await memberships.ListByPrincipalAsync(tenant, actor, ct))
            .FirstOrDefault(member => member.ProjectId == project && member.Status == ProjectMembershipStatus.Active)?.Role;

    /// <summary>
    /// The project's items within the ceiling whose outline ancestors are within it too, so a classified part of the plan
    /// does not show through what hangs under it.
    /// </summary>
    private async Task<Dictionary<KnowledgeItemId, KnowledgeItem>> VisibleItemsAsync(TenantId tenant, ProjectId project,
        Classification ceiling, CancellationToken ct)
    {
        var all = (await items.ListByProjectAsync(tenant, project, ct)).ToDictionary(item => item.Id);
        var parents = (await plans.ListNodesAsync(tenant, project, ct)).ToDictionary(node => node.ItemId, node => node.ParentItemId);
        bool Visible(KnowledgeItemId id)
        {
            for (KnowledgeItemId? cursor = id; cursor is not null; cursor = parents.GetValueOrDefault(cursor))
            {
                if (!all.TryGetValue(cursor, out var item) || item.Classification > ceiling)
                    return false;
            }
            return true;
        }
        return all.Where(entry => Visible(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value);
    }
}
