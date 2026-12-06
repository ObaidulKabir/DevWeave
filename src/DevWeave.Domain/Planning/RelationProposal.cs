using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Domain.Planning;

public sealed record RelationProposalId(Guid Value)
{
    public static RelationProposalId New() => new(Guid.NewGuid());
}

/// <summary>
/// An agent's suggestion that two Knowledge items are related, or that an existing relationship should say something
/// else. The design does not change until a person accepts it, which creates the relationship (and ends the one it
/// replaces).
/// </summary>
public sealed class RelationProposal
{
    public RelationProposalId Id { get; private set; } = null!;
    public TenantId TenantId { get; private set; } = null!;
    public ProjectId ProjectId { get; private set; } = null!;
    public KnowledgeItemId SourceItemId { get; private set; } = null!;
    public KnowledgeItemId TargetItemId { get; private set; } = null!;
    public string RelationTypeCode { get; private set; } = "";
    /// <summary>Why the proposer thinks so. It becomes the relationship's reason.</summary>
    public string Rationale { get; private set; } = "";
    public string? Details { get; private set; }
    /// <summary>The relationship this one corrects, or null when it is a new one.</summary>
    public RelationshipId? ReplacesRelationshipId { get; private set; }
    public PrincipalId ProposedBy { get; private set; } = null!;
    public DateTimeOffset ProposedAt { get; private set; }
    public PlanProposalStatus Status { get; private set; }
    public RelationshipId? ResolvedRelationshipId { get; private set; }
    public PrincipalId? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? DecisionNote { get; private set; }

    private RelationProposal() { }

    public static RelationProposal Propose(TenantId tenant, ProjectId project, KnowledgeItemId source, KnowledgeItemId target,
        string relationTypeCode, string rationale, string? details, RelationshipId? replaces, PrincipalId actor)
    {
        if (string.IsNullOrWhiteSpace(relationTypeCode))
            throw new ArgumentException("Relation type code is required.");
        if (string.IsNullOrWhiteSpace(rationale) || rationale.Length > 2000)
            throw new ArgumentException("A proposed relation needs a rationale of at most 2000 characters: why is it true?");
        return new RelationProposal
        {
            Id = RelationProposalId.New(), TenantId = tenant, ProjectId = project, SourceItemId = source, TargetItemId = target,
            RelationTypeCode = relationTypeCode.Trim(), Rationale = rationale.Trim(), Details = details,
            ReplacesRelationshipId = replaces, ProposedBy = actor, ProposedAt = DateTimeOffset.UtcNow,
            Status = PlanProposalStatus.Proposed,
        };
    }

    public void Decide(PrincipalId reviewer, RelationshipId? created, string? note)
    {
        if (note is { Length: > 2000 })
            throw new ArgumentException("Decision note must be at most 2000 characters.");
        if (Status != PlanProposalStatus.Proposed)
            throw new InvalidOperationException("Proposal has already been decided.");
        Status = created is null ? PlanProposalStatus.Rejected : PlanProposalStatus.Accepted;
        ResolvedRelationshipId = created;
        ReviewedBy = reviewer;
        ReviewedAt = DateTimeOffset.UtcNow;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }
}
