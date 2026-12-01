using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Planning;

public sealed record WorkItemProposalId(Guid Value)
{
    public static WorkItemProposalId New() => new(Guid.NewGuid());
}

/// <summary>
/// An agent's suggestion for a unit of claimable work against one reviewed outline item. Nothing becomes work until a
/// person creates it: deciding "accept" creates the real work item, links it to the pinned revision and wires the
/// dependencies in one step. The dependencies are those inferred from the graph when the proposal was filed.
/// </summary>
public sealed class WorkItemProposal
{
    public WorkItemProposalId Id { get; private set; } = null!;
    public TenantId TenantId { get; private set; } = null!;
    public ProjectId ProjectId { get; private set; } = null!;
    /// <summary>The reviewed outline item this work delivers.</summary>
    public KnowledgeItemId KnowledgeItemId { get; private set; } = null!;
    /// <summary>The reviewed revision the proposal was written against; the created work is pinned to it.</summary>
    public KnowledgeRevisionId RevisionId { get; private set; } = null!;
    public string Key { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";
    /// <summary>Existing work items this one waits for, as raw ids so the column stays a plain uuid array.</summary>
    public List<Guid> DependsOnWorkItemIds { get; private set; } = [];
    public PrincipalId ProposedBy { get; private set; } = null!;
    public DateTimeOffset ProposedAt { get; private set; }
    public PlanProposalStatus Status { get; private set; }
    public WorkItemId? ResolvedWorkItemId { get; private set; }
    public PrincipalId? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? DecisionNote { get; private set; }

    private WorkItemProposal() { }

    public static WorkItemProposal Propose(TenantId tenant, ProjectId project, KnowledgeItemId item, KnowledgeRevisionId revision,
        string key, string title, string description, IEnumerable<WorkItemId> dependsOn, PrincipalId actor)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || string.IsNullOrWhiteSpace(title) || title.Length > 200 ||
            string.IsNullOrWhiteSpace(description) || description.Length > 4000)
            throw new ArgumentException("A work proposal requires a key, a title and a description within field limits.");
        return new WorkItemProposal
        {
            Id = WorkItemProposalId.New(), TenantId = tenant, ProjectId = project, KnowledgeItemId = item, RevisionId = revision,
            Key = key.Trim(), Title = title.Trim(), Description = description.Trim(),
            DependsOnWorkItemIds = dependsOn.Select(id => id.Value).Distinct().ToList(),
            ProposedBy = actor, ProposedAt = DateTimeOffset.UtcNow, Status = PlanProposalStatus.Proposed,
        };
    }

    public void Decide(PrincipalId reviewer, WorkItemId? created, string? note)
    {
        if (note is { Length: > 2000 })
            throw new ArgumentException("Decision note must be at most 2000 characters.");
        if (Status != PlanProposalStatus.Proposed)
            throw new InvalidOperationException("Proposal has already been decided.");
        Status = created is null ? PlanProposalStatus.Rejected : PlanProposalStatus.Accepted;
        ResolvedWorkItemId = created;
        ReviewedBy = reviewer;
        ReviewedAt = DateTimeOffset.UtcNow;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }
}
