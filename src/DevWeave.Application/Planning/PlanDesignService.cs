using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Knowledge;
using DevWeave.Application.Lifecycle;
using DevWeave.Application.Relations;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Schema;

namespace DevWeave.Application.Planning;

public sealed record PlanOutlineView(
    IReadOnlyList<PlanOutlineNode> Nodes,
    IReadOnlyList<PlanWorkLink> Links,
    IReadOnlyList<PlanExpansionProposal> Proposals);

/// <summary>
/// The Knowledge item created (or found) alongside an expansion proposal, so a reviewer has something to review
/// straight away. HasContent is false when the type's schema could not be seeded from the rationale; the reviewer
/// then adds the content before approving.
/// </summary>
public sealed record ExpansionDraft(KnowledgeItem Item, bool Created, bool HasContent);

public sealed record ExpansionProposed(PlanExpansionProposal Proposal, ExpansionDraft Draft);

public sealed partial class PlanDesignService(
    IPlanDesignRepository plans,
    IKnowledgeItemRepository items,
    IKnowledgeRevisionRepository revisions,
    IWorkPlanningRepository work,
    IRelationshipRepository relationships,
    IProjectRepository projects,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IAgentGrantRepository grants,
    IAgentCredentialRepository credentials,
    IContentInspector inspector,
    IAuditRepository audit,
    CreateKnowledgeItem createItem,
    CreateWorkItem createWork,
    RelationshipRules relationshipRules,
    CreateRelationship createRelationship,
    AddRevision addRevision,
    ISchemaDefinitionRepository schemas,
    ITransactionRunner transactions,
    IUnitOfWork uow)
{
    public async Task<PlanOutlineView> ReadAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: false, review: false, ct);
        var nodes = await plans.ListNodesAsync(tenant, project, ct);
        var links = await plans.ListLinksAsync(tenant, project, ct);
        var proposals = await plans.ListProposalsAsync(tenant, project, ct);
        if (principal.Type == PrincipalType.Human)
            return new(nodes, links, proposals);

        // Do not disclose even the identity of a classified ancestor or its descendants.
        var visible = new HashSet<KnowledgeItemId>();
        var byId = nodes.ToDictionary(n => n.ItemId);
        foreach (var node in nodes)
        {
            var item = await items.GetByIdAsync(tenant, node.ItemId, ct);
            if (item is null || item.Classification > ceiling)
                continue;
            var parent = node.ParentItemId;
            var ancestorsVisible = true;
            while (parent is not null)
            {
                if (!byId.TryGetValue(parent, out var ancestor))
                {
                    ancestorsVisible = false;
                    break;
                }
                var ancestorItem = await items.GetByIdAsync(tenant, parent, ct);
                if (ancestorItem is null || ancestorItem.Classification > ceiling)
                {
                    ancestorsVisible = false;
                    break;
                }
                parent = ancestor.ParentItemId;
            }
            if (ancestorsVisible) visible.Add(node.ItemId);
        }
        return new(
            nodes.Where(n => visible.Contains(n.ItemId)).ToArray(),
            links.Where(l => visible.Contains(l.KnowledgeItemId)).ToArray(),
            proposals.Where(p => p.ProposedBy == actor && visible.Contains(p.ParentItemId)).ToArray());
    }

    public async Task<PlanOutlineNode> AttachAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId itemId, KnowledgeItemId? parentId, int position, CancellationToken ct = default)
    {
        await EnsureHumanWriterAsync(tenant, project, actor, ct);
        var item = await RequireItemAsync(tenant, project, itemId, ct);
        if (item.CurrentRevisionId is null)
            throw new ConflictException("Outline items need a committed Knowledge revision.");
        if (await plans.GetNodeAsync(tenant, project, itemId, ct) is not null)
            throw new ConflictException("Knowledge item already belongs to the outline.");

        var nodes = await plans.ListNodesAsync(tenant, project, ct);
        var root = nodes.SingleOrDefault(n => n.ParentItemId is null);
        PlanOutlineNode? parent = null;
        if (parentId is null)
        {
            if (nodes.Count != 0)
                throw new ConflictException("A project has only one outline root.");
        }
        else
        {
            parent = await plans.GetNodeAsync(tenant, project, parentId, ct)
                ?? throw new NotFoundException("Parent is not in this project's outline.");
            if (root is null || parent.RootItemId != root.ItemId)
                throw new ConflictException("Outline parent is not connected to the project root.");
        }
        var node = PlanOutlineNode.Create(tenant, project, itemId, parent?.RootItemId ?? itemId, parentId, position, actor);
        await plans.AddNodeAsync(node, ct);
        await uow.SaveChangesAsync(ct);
        return node;
    }

    public async Task<PlanOutlineNode> MoveAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId itemId, KnowledgeItemId newParentId, int position, CancellationToken ct = default)
    {
        await EnsureHumanWriterAsync(tenant, project, actor, ct);
        var node = await plans.GetNodeAsync(tenant, project, itemId, ct)
            ?? throw new NotFoundException("Outline item was not found.");
        if (node.ParentItemId is null)
            throw new ConflictException("The outline root cannot be moved.");

        var nodes = await plans.ListNodesAsync(tenant, project, ct);
        var root = nodes.SingleOrDefault(n => n.ParentItemId is null)
            ?? throw new ConflictException("Outline has no root.");
        var newParent = await plans.GetNodeAsync(tenant, project, newParentId, ct)
            ?? throw new NotFoundException("New parent is not in this project's outline.");
        if (newParent.RootItemId != root.ItemId)
            throw new ConflictException("New parent is not connected to the project root.");
        if (WouldCreateCycle(nodes, itemId, newParentId))
            throw new ConflictException("Cannot move an item under one of its descendants.");

        var previousParent = node.ParentItemId;
        node.Reparent(newParentId, root.ItemId, position);
        await audit.AddAsync(
            AuditRecord.Record(
                tenant,
                actor,
                "plan.outline.moved",
                "PlanOutlineNode",
                itemId.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = project.Value,
                    itemId = itemId.Value,
                    previousParentId = previousParent?.Value,
                    newParentId = newParentId.Value,
                    position,
                }),
                correlationId: null),
            ct);
        await uow.SaveChangesAsync(ct);
        return node;
    }

    public async Task DetachAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId itemId, CancellationToken ct = default)
    {
        await EnsureHumanWriterAsync(tenant, project, actor, ct);
        var node = await plans.GetNodeAsync(tenant, project, itemId, ct)
            ?? throw new NotFoundException("Outline item was not found.");
        if (node.ParentItemId is null)
            throw new ConflictException("The outline root cannot be detached. Attach a different root only after removing the whole outline.");
        var nodes = await plans.ListNodesAsync(tenant, project, ct);
        if (nodes.Any(n => n.ParentItemId == itemId))
            throw new ConflictException("Detach children first, or move them under another parent.");
        if ((await plans.ListLinksAsync(tenant, project, ct)).Any(l => l.KnowledgeItemId == itemId))
            throw new ConflictException("Work is still linked to this item. Remove or move those work links before detaching it.");

        var previousParent = node.ParentItemId;
        await plans.RemoveNodeAsync(node, ct);
        await audit.AddAsync(
            AuditRecord.Record(
                tenant,
                actor,
                "plan.outline.detached",
                "PlanOutlineNode",
                itemId.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = project.Value,
                    itemId = itemId.Value,
                    previousParentId = previousParent?.Value,
                }),
                correlationId: null),
            ct);
        await uow.SaveChangesAsync(ct);
    }

    private static bool WouldCreateCycle(
        IReadOnlyList<PlanOutlineNode> nodes,
        KnowledgeItemId movingId,
        KnowledgeItemId newParentId)
    {
        var parentByItem = nodes.ToDictionary(n => n.ItemId, n => n.ParentItemId);
        KnowledgeItemId? cursor = newParentId;
        while (cursor is not null)
        {
            if (cursor == movingId)
                return true;
            parentByItem.TryGetValue(cursor, out cursor);
        }
        return false;
    }

    public async Task<PlanWorkLink> LinkAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        WorkItemId workId, KnowledgeItemId itemId, KnowledgeRevisionId revisionId, CancellationToken ct = default)
    {
        await EnsureHumanWriterAsync(tenant, project, actor, ct);
        _ = await work.GetWorkItemAsync(tenant, project, workId, ct)
            ?? throw new NotFoundException("Work item was not found in this project.");
        var item = await RequireItemAsync(tenant, project, itemId, ct);
        var revision = await revisions.GetByIdAsync(tenant, revisionId, ct);
        if (revision is null || revision.KnowledgeItemId != itemId)
            throw new NotFoundException("Revision does not belong to this Knowledge item.");
        if (item.CurrentRevisionId != revisionId || item.ReviewState != ReviewState.Reviewed)
            throw new ConflictException("Work links require the current human-reviewed Knowledge revision.");
        if (await plans.GetNodeAsync(tenant, project, itemId, ct) is null)
            throw new ConflictException("Knowledge item must belong to the project outline.");
        var existing = (await plans.ListLinksAsync(tenant, project, ct))
            .Where(l => l.WorkItemId == workId && l.KnowledgeItemId == itemId)
            .ToList();
        if (existing.Any(l => l.RevisionId == revisionId))
            throw new ConflictException("This revision is already linked to the work item.");

        // Linking a newer revision re-pins the work item: the older pins are replaced, so a revised item
        // stops reporting stale links once someone has looked at the change and re-pinned.
        foreach (var old in existing)
            await plans.RemoveLinkAsync(old, ct);

        var link = PlanWorkLink.Create(tenant, project, workId, itemId, revisionId, actor);
        await plans.AddLinkAsync(link, ct);
        await audit.AddAsync(
            AuditRecord.Record(
                tenant,
                actor,
                existing.Count == 0 ? "plan.work-link.created" : "plan.work-link.repinned",
                "PlanWorkLink",
                link.Id.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = project.Value,
                    workItemId = workId.Value,
                    knowledgeItemId = itemId.Value,
                    revisionId = revisionId.Value,
                    replacedRevisionIds = existing.Select(l => l.RevisionId.Value).ToArray(),
                }),
                correlationId: null),
            ct);
        await uow.SaveChangesAsync(ct);
        return link;
    }

    /// <summary>Removes every link between a work item and a knowledge item, with an audit record.</summary>
    public async Task<int> UnlinkAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        WorkItemId workId, KnowledgeItemId itemId, CancellationToken ct = default)
    {
        await EnsureHumanWriterAsync(tenant, project, actor, ct);
        var links = (await plans.ListLinksAsync(tenant, project, ct))
            .Where(l => l.WorkItemId == workId && l.KnowledgeItemId == itemId)
            .ToList();
        if (links.Count == 0)
            throw new NotFoundException("This work item is not linked to that Knowledge item.");

        foreach (var link in links)
            await plans.RemoveLinkAsync(link, ct);

        await audit.AddAsync(
            AuditRecord.Record(
                tenant,
                actor,
                "plan.work-link.removed",
                "PlanWorkLink",
                $"{workId.Value}:{itemId.Value}",
                JsonSerializer.Serialize(new
                {
                    projectId = project.Value,
                    workItemId = workId.Value,
                    knowledgeItemId = itemId.Value,
                    revisionIds = links.Select(l => l.RevisionId.Value).ToArray(),
                }),
                correlationId: null),
            ct);
        await uow.SaveChangesAsync(ct);
        return links.Count;
    }

    public async Task<PlanExpansionProposal> ProposeAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId parentId, string key, string title, string typeId, string rationale, CancellationToken ct = default) =>
        (await ProposeWithDraftAsync(tenant, project, actor, parentId, key, title, typeId, rationale, ct)).Proposal;

    /// <summary>
    /// Records an expansion proposal and, in the same transaction, the matching Knowledge item as an unreviewed draft:
    /// same key, title and type, seeded from the rationale where the type's schema allows. Nothing is approved. The
    /// reviewer reviews the draft, then accepts the proposal against it, so there is no step of creating the item by
    /// hand and no dead end where nothing matches. An item that already matches is reused; one that shares the key
    /// but differs in title or type is refused, because no matching item could ever be accepted.
    /// </summary>
    public async Task<ExpansionProposed> ProposeWithDraftAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItemId parentId, string key, string title, string typeId, string rationale, CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: true, review: false, ct);
        var parent = await RequireItemAsync(tenant, project, parentId, ct);
        if (await plans.GetNodeAsync(tenant, project, parentId, ct) is null || parent.Classification > ceiling)
            throw new NotFoundException("Parent is not accessible in the outline.");
        if (principal.Type == PrincipalType.AiAgent)
        {
            var ancestor = (await plans.GetNodeAsync(tenant, project, parentId, ct))!.ParentItemId;
            while (ancestor is not null)
            {
                var ancestorItem = await RequireItemAsync(tenant, project, ancestor, ct);
                if (ancestorItem.Classification > ceiling)
                    throw new NotFoundException("Parent is not accessible in the outline.");
                ancestor = (await plans.GetNodeAsync(tenant, project, ancestor, ct))?.ParentItemId;
            }
        }
        var proposal = PlanExpansionProposal.Propose(tenant, project, parentId, key, title, typeId, rationale, actor);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { proposal.Key, proposal.Title, proposal.TypeId, proposal.Rationale }));
        var inspection = await inspector.InspectAsync("", "application/json", bytes, ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException("Proposal was rejected by content policy.", inspection.Reasons);
        if (principal.Type == PrincipalType.AiAgent && parent.ReviewState != ReviewState.Reviewed)
            throw new ConflictException("Agents may expand only human-reviewed Knowledge.");
        ExpansionDraft? draft = null;
        await transactions.ExecuteAsync(async innerCt =>
        {
            draft = await EnsureDraftAsync(tenant, project, actor, parent, proposal, innerCt);
            await plans.AddProposalAsync(proposal, innerCt);
            await uow.SaveChangesAsync(innerCt);
        }, ct);
        return new ExpansionProposed(proposal, draft!);
    }

    private async Task<ExpansionDraft> EnsureDraftAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeItem parent, PlanExpansionProposal proposal, CancellationToken ct)
    {
        var existing = (await items.ListByProjectAsync(tenant, project, ct))
            .FirstOrDefault(i => string.Equals(i.Key, proposal.Key, StringComparison.Ordinal));
        if (existing is not null)
        {
            if (existing.Title != proposal.Title || existing.TypeId != proposal.TypeId)
                throw new ConflictException(
                    $"A Knowledge item with key '{proposal.Key}' already exists with a different title or type, so a matching item could never be accepted. " +
                    "Use another key, or the existing item's title and type.");
            return new ExpansionDraft(existing, Created: false, HasContent: existing.CurrentRevisionId is not null);
        }

        // The newest active version, compared as numbers so 1.10 comes after 1.9.
        var schema = (await schemas.ListAsync(ct))
            .Where(s => s.IsActive && string.Equals(s.Namespace, proposal.TypeId, StringComparison.Ordinal))
            .OrderByDescending(s => s.Version, Comparer<string>.Create(CanonicalKnowledgeCatalogue.CompareVersions))
            .FirstOrDefault()
            ?? throw new NotFoundException(
                $"No active schema '{proposal.TypeId}' is registered, so a draft Knowledge item cannot be created for the proposal. Use a typeId from list_schemas.");

        var isObject = IsObjectSchema(schema.Document);
        var item = await createItem.ExecuteAsync(
            tenant, project, proposal.Key, proposal.Title, parent.Classification,
            isObject ? RepresentationKind.StructuredData : RepresentationKind.Text,
            proposal.TypeId, schema.Version, actor, ct,
            description: Truncate($"Draft created with an expansion proposal. Rationale: {proposal.Rationale}", 500));

        var hasContent = false;
        var seed = SchemaSeedContent.TryBuild(schema.Document, proposal.Rationale);
        if (seed is not null)
        {
            try
            {
                await addRevision.ExecuteAsync(
                    tenant, item.Id, 0, schema.Version, seed, actor,
                    "Draft seeded from the expansion proposal's rationale. Edit it before approving.", null, null, ct);
                hasContent = true;
            }
            catch (PayloadValidationException)
            {
                // The schema wants something the seed could not provide. Keep the item as an empty draft.
            }
            catch (ProhibitedContentException)
            {
                // The rationale passed the proposal's own inspection; if revision content is refused, leave no content.
            }
        }

        return new ExpansionDraft(item, Created: true, hasContent);
    }

    private static bool IsObjectSchema(string schemaJson)
    {
        try
        {
            using var document = JsonDocument.Parse(schemaJson);
            return document.RootElement.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String &&
                   type.GetString() == "object";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    public async Task<PlanExpansionProposal> DecideAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        PlanExpansionProposalId proposalId, KnowledgeItemId? acceptedItem, string? note = null, CancellationToken ct = default)
    {
        await AuthorizeAsync(tenant, project, actor, write: true, review: true, ct);
        var proposal = await plans.GetProposalAsync(tenant, project, proposalId, ct)
            ?? throw new NotFoundException("Proposal was not found in this project.");
        if (proposal.Status != PlanProposalStatus.Proposed)
            throw new ConflictException("Proposal has already been decided.");
        if (proposal.ProposedBy == actor)
            throw new ConflictException("A proposer cannot review their own expansion.");
        if (acceptedItem is not null)
        {
            var item = await RequireItemAsync(tenant, project, acceptedItem, ct);
            if (item.Key != proposal.Key || item.Title != proposal.Title || item.TypeId != proposal.TypeId ||
                item.CurrentRevisionId is null || item.ReviewState != ReviewState.Reviewed)
                throw new ConflictException("Accepted item must match the proposal and have a human-reviewed revision.");
            if (await plans.GetNodeAsync(tenant, project, proposal.ParentItemId, ct) is null)
                throw new ConflictException("Proposal parent is no longer in the outline.");
            if (await plans.GetNodeAsync(tenant, project, acceptedItem, ct) is not null)
                throw new ConflictException("Accepted item already belongs to the outline.");
            var parent = (await plans.GetNodeAsync(tenant, project, proposal.ParentItemId, ct))!;
            await plans.AddNodeAsync(PlanOutlineNode.Create(tenant, project, acceptedItem,
                parent.RootItemId, parent.ItemId, (await plans.ListNodesAsync(tenant, project, ct)).Count, actor), ct);
        }
        proposal.Decide(actor, acceptedItem, note);
        await uow.SaveChangesAsync(ct);
        return proposal;
    }

    private async Task<KnowledgeItem> RequireItemAsync(TenantId tenant, ProjectId project, KnowledgeItemId id, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(tenant, id, ct);
        return item is not null && item.ProjectId == project
            ? item : throw new NotFoundException("Knowledge item was not found in this project.");
    }

    private async Task EnsureHumanWriterAsync(TenantId tenant, ProjectId project, PrincipalId actor, CancellationToken ct)
    {
        var (principal, _) = await AuthorizeAsync(tenant, project, actor, write: true, review: false, ct);
        if (principal.Type != PrincipalType.Human)
            throw new UnauthorizedTenantException("Only humans can change the plan outline or pin Work revisions.");
    }

    private async Task<(Principal Principal, Classification Ceiling)> AuthorizeAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, bool write, bool review, CancellationToken ct)
    {
        _ = await projects.GetByIdAsync(tenant, project, ct)
            ?? throw new NotFoundException("Project was not found.");
        var principal = await principals.GetByIdAsync(tenant, actor, ct);
        if (principal is null || !principal.IsActive)
            throw new NotFoundException("Actor was not found.");
        var member = (await memberships.ListByPrincipalAsync(tenant, actor, ct))
            .FirstOrDefault(m => m.ProjectId == project && m.Status == ProjectMembershipStatus.Active)
            ?? throw new NotFoundException("Project was not found.");
        if (principal.Type == PrincipalType.Human)
        {
            if ((write && member.Role == ProjectRole.Viewer) ||
                (review && member.Role is not (ProjectRole.Owner or ProjectRole.Admin)))
                throw new NotFoundException("Project was not found.");
            return (principal, Classification.Restricted);
        }
        if (principal.Type != PrincipalType.AiAgent || review)
            throw new UnauthorizedTenantException("Actor cannot review planning proposals.");
        if (!(await credentials.ListForAgentAsync(tenant, actor, ct)).Any(c => c.IsActive(DateTimeOffset.UtcNow)))
            throw new UnauthorizedTenantException("Agent has no active credential.");
        var authorized = (await grants.ListForAgentAsync(tenant, actor, ct))
            .Where(g => g.IsActive(DateTimeOffset.UtcNow) && g.CoversProject(project) &&
                        g.Capability == (write ? AgentCapability.WriteKnowledge : AgentCapability.ReadKnowledge))
            .ToArray();
        if (authorized.Length == 0)
            throw new UnauthorizedTenantException("Agent lacks a project planning capability.");
        return (principal, authorized.Max(g => g.ClassificationCeiling));
    }
}
