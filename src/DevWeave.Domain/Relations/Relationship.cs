using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Relations;

/// <summary>
/// A typed, directed edge between two <see cref="KnowledgeItem"/>s (SRS REL-001). The edge is owned
/// by one tenant and one project and conforms (at creation, validated in the application layer) to an
/// Active <see cref="RelationType"/>. Revocation is terminal and hides the edge from traversal.
/// </summary>
public sealed class Relationship
{
    public RelationshipId Id { get; }
    public TenantId TenantId { get; }
    public ProjectId ProjectId { get; }
    public KnowledgeItemId SourceItemId { get; }
    public KnowledgeItemId TargetItemId { get; }
    public string RelationTypeCode { get; }
    public string? Rationale { get; }
    public string? SourceReference { get; }
    public DateTimeOffset? ValidFrom { get; }
    public DateTimeOffset? ValidTo { get; }

    /// <summary>What the relation adds to its two ends, as a JSON object of <see cref="RelationDetails"/>; null when it adds nothing.</summary>
    public string? Details { get; }
    public RelationshipStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public PrincipalId CreatedBy { get; }

    private Relationship(
        RelationshipId id,
        TenantId tenantId,
        ProjectId projectId,
        KnowledgeItemId sourceItemId,
        KnowledgeItemId targetItemId,
        string relationTypeCode,
        string? rationale,
        string? sourceReference,
        DateTimeOffset? validFrom,
        DateTimeOffset? validTo,
        RelationshipStatus status,
        DateTimeOffset createdAt,
        DateTimeOffset? revokedAt,
        PrincipalId createdBy,
        string? details)
    {
        Id = id;
        TenantId = tenantId;
        ProjectId = projectId;
        SourceItemId = sourceItemId;
        TargetItemId = targetItemId;
        RelationTypeCode = relationTypeCode;
        Rationale = rationale;
        SourceReference = sourceReference;
        ValidFrom = validFrom;
        ValidTo = validTo;
        Status = status;
        CreatedAt = createdAt;
        RevokedAt = revokedAt;
        CreatedBy = createdBy;
        Details = details;
    }

    public static Relationship Create(
        TenantId tenantId,
        ProjectId projectId,
        KnowledgeItemId sourceItemId,
        KnowledgeItemId targetItemId,
        string relationTypeCode,
        PrincipalId createdBy,
        string? rationale = null,
        string? sourceReference = null,
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validTo = null,
        string? details = null)
    {
        if (string.IsNullOrWhiteSpace(relationTypeCode))
            throw new ArgumentException("Relation type code is required.", nameof(relationTypeCode));
        if (validFrom is { } from && validTo is { } to && to < from)
            throw new ArgumentException("ValidTo cannot precede ValidFrom.", nameof(validTo));
        if (rationale is not null && string.IsNullOrWhiteSpace(rationale))
            throw new ArgumentException("Rationale cannot be empty when provided.", nameof(rationale));
        if (sourceReference is not null && string.IsNullOrWhiteSpace(sourceReference))
            throw new ArgumentException("Source reference cannot be empty when provided.", nameof(sourceReference));

        if (details is { Length: > RelationDetails.MaxLength })
            throw new ArgumentException($"Relationship details cannot exceed {RelationDetails.MaxLength} characters.", nameof(details));

        return new Relationship(
            RelationshipId.New(),
            tenantId,
            projectId,
            sourceItemId,
            targetItemId,
            relationTypeCode.Trim(),
            rationale?.Trim(),
            sourceReference?.Trim(),
            validFrom,
            validTo,
            RelationshipStatus.Active,
            DateTimeOffset.UtcNow,
            revokedAt: null,
            createdBy,
            details);
    }

    public void Revoke()
    {
        if (Status == RelationshipStatus.Revoked)
            throw new InvalidOperationException("Relationship is already revoked.");

        Status = RelationshipStatus.Revoked;
        RevokedAt = DateTimeOffset.UtcNow;
    }
}
