using DevWeave.Application.Abstractions;
using DevWeave.Application.Knowledge;
using System.Text;
using System.Text.Json;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Planning;

/// <summary>
/// A work proposal and where its dependencies came from: the ones the proposer named and the ones read off the graph
/// (work already linked to the items this item depends on), so the reviewer sees why each dependency is there.
/// </summary>
public sealed record WorkProposed(
    WorkItemProposal Proposal,
    IReadOnlyList<WorkItemId> InferredDependencies,
    IReadOnlyList<WorkItemId> NamedDependencies);

public sealed partial class PlanDesignService
{
    public async Task<IReadOnlyList<WorkItemProposal>> ListWorkProposalsAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: false, review: false, ct);
        var proposals = await plans.ListWorkProposalsAsync(tenant, project, ct);
        if (principal.Type == PrincipalType.Human)
            return proposals;
        // An agent sees only its own proposals, and only for items it is cleared to read.
        var visible = new List<WorkItemProposal>();
        foreach (var proposal in proposals.Where(p => p.ProposedBy == actor))
        {
            if (await IsVisibleToAsync(tenant, project, proposal.KnowledgeItemId, ceiling, ct))
                visible.Add(proposal);
        }
        return visible;
    }

    /// <summary>
    /// Files a proposal for one unit of claimable work against a reviewed outline item. Dependencies are the ones named
    /// plus the ones the graph implies: when the item depends on other items, the work already linked to those items.
    /// Nothing is created; a person decides.
    /// </summary>
    public async Task<WorkProposed> ProposeWorkAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId itemId, string key, string title, string description, IReadOnlyList<WorkItemId> dependsOn,
        CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: true, review: false, ct);
        var item = await RequireItemAsync(tenant, project, itemId, ct);
        if (await plans.GetNodeAsync(tenant, project, itemId, ct) is null ||
            !await IsVisibleToAsync(tenant, project, itemId, ceiling, ct))
            throw new NotFoundException("Knowledge item is not accessible in the outline.");
        if (item.CurrentRevisionId is null || item.ReviewState != ReviewState.Reviewed)
            throw new ConflictException("Work can only be proposed against a human-reviewed Knowledge revision.");
        if (await work.WorkItemKeyExistsAsync(tenant, project, key.Trim(), ct))
            throw new ConflictException($"Work item key '{key.Trim()}' already exists in this project.");
        if ((await plans.ListWorkProposalsAsync(tenant, project, ct)).Any(p =>
                p.Status == PlanProposalStatus.Proposed && string.Equals(p.Key, key.Trim(), StringComparison.Ordinal)))
            throw new ConflictException($"A proposal for work key '{key.Trim()}' is already waiting for review.");

        var named = dependsOn.Distinct().ToArray();
        foreach (var id in named)
        {
            if (await work.GetWorkItemAsync(tenant, project, id, ct) is null)
                throw new NotFoundException($"Dependency '{id.Value}' was not found within this project.");
        }
        var inferred = (await InferDependenciesAsync(tenant, project, itemId, ct)).Except(named).ToArray();

        var proposal = WorkItemProposal.Propose(tenant, project, itemId, item.CurrentRevisionId, key, title, description,
            named.Concat(inferred), actor);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { proposal.Key, proposal.Title, proposal.Description }));
        var inspection = await inspector.InspectAsync("", "application/json", bytes, ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException("Proposal was rejected by content policy.", inspection.Reasons);

        await plans.AddWorkProposalAsync(proposal, ct);
        await audit.AddAsync(
            AuditRecord.Record(tenant, actor, "plan.work-proposal.created", "WorkItemProposal", proposal.Id.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = project.Value,
                    knowledgeItemId = itemId.Value,
                    revisionId = item.CurrentRevisionId.Value,
                    proposedBy = principal.Type.ToString(),
                }), correlationId: null), ct);
        await uow.SaveChangesAsync(ct);
        return new WorkProposed(proposal, inferred.ToArray(), named);
    }

    /// <summary>
    /// A reviewer's decision. Accepting creates the work item, pins it to the reviewed revision and wires the dependencies
    /// in one transaction; rejecting records why. The proposer cannot review its own proposal, and a requirement that was
    /// revised since the proposal was filed can only be rejected, because the work was written against older content.
    /// </summary>
    public async Task<(WorkItemProposal Proposal, WorkItem? Work)> DecideWorkAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, WorkItemProposalId proposalId, bool accept, string? note, CancellationToken ct = default)
    {
        await AuthorizeAsync(tenant, project, actor, write: true, review: true, ct);
        var proposal = await plans.GetWorkProposalAsync(tenant, project, proposalId, ct)
            ?? throw new NotFoundException("Work proposal was not found in this project.");
        if (proposal.Status != PlanProposalStatus.Proposed)
            throw new ConflictException("Proposal has already been decided.");
        if (proposal.ProposedBy == actor)
            throw new ConflictException("A proposer cannot review its own work proposal.");
        if (!accept)
        {
            proposal.Decide(actor, null, note);
            await uow.SaveChangesAsync(ct);
            return (proposal, null);
        }

        var item = await RequireItemAsync(tenant, project, proposal.KnowledgeItemId, ct);
        if (item.CurrentRevisionId != proposal.RevisionId || item.ReviewState != ReviewState.Reviewed)
            throw new ConflictException(
                "The requirement changed after this work was proposed. Reject the proposal and propose the work again.");

        WorkItem? created = null;
        await transactions.ExecuteAsync(async innerCt =>
        {
            created = await createWork.ExecuteAsync(tenant, project, proposal.Key, proposal.Title, proposal.Description,
                milestoneId: null, ownerId: null, dueAt: null, WorkPriority.Normal, actor,
                proposal.DependsOnWorkItemIds.Select(id => new WorkItemId(id)).ToArray(), innerCt);
            await LinkAsync(tenant, project, actor, created.Id, proposal.KnowledgeItemId, proposal.RevisionId, innerCt);
            proposal.Decide(actor, created.Id, note);
            await uow.SaveChangesAsync(innerCt);
        }, ct);
        return (proposal, created);
    }

    /// <summary>
    /// Work that already delivers what this item depends on: follow the item's active depends-on edges to the items it
    /// needs, then take the work linked to those items. An item with no such edges has no inferred dependency.
    /// </summary>
    private async Task<IReadOnlyList<WorkItemId>> InferDependenciesAsync(TenantId tenant, ProjectId project,
        KnowledgeItemId itemId, CancellationToken ct)
    {
        var needed = (await relationships.ListOutgoingAsync(tenant, itemId, ct))
            .Where(r => r.ProjectId == project && r.Status == RelationshipStatus.Active &&
                        r.RelationTypeCode == RelationTypeCodes.DependsOn)
            .Select(r => r.TargetItemId)
            .ToHashSet();
        if (needed.Count == 0)
            return [];
        return (await plans.ListLinksAsync(tenant, project, ct))
            .Where(link => needed.Contains(link.KnowledgeItemId))
            .Select(link => link.WorkItemId)
            .Distinct()
            .ToArray();
    }

    private async Task<bool> IsVisibleToAsync(TenantId tenant, ProjectId project, KnowledgeItemId itemId,
        Classification ceiling, CancellationToken ct)
    {
        KnowledgeItemId? cursor = itemId;
        while (cursor is not null)
        {
            var item = await items.GetByIdAsync(tenant, cursor, ct);
            if (item is null || item.ProjectId != project || item.Classification > ceiling)
                return false;
            cursor = (await plans.GetNodeAsync(tenant, project, cursor, ct))?.ParentItemId;
        }
        return true;
    }
}
