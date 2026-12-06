using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Relations;

/// <summary>
/// Creates a typed, directed relationship between two knowledge items (SRS REL-001) once <see cref="RelationshipRules"/>
/// allows it. A relationship is never edited: correcting one ends it and creates another in the same save, so what the
/// design said before stays readable.
/// </summary>
public sealed class CreateRelationship
{
    private readonly IRelationshipRepository _relationships;
    private readonly RelationshipRules _rules;
    private readonly IProjectMembershipRepository _memberships;
    private readonly IAuditRepository _audit;
    private readonly IUnitOfWork _unitOfWork;

    public CreateRelationship(
        IRelationshipRepository relationships,
        RelationshipRules rules,
        IProjectMembershipRepository memberships,
        IAuditRepository audit,
        IUnitOfWork unitOfWork)
    {
        _relationships = relationships;
        _rules = rules;
        _memberships = memberships;
        _audit = audit;
        _unitOfWork = unitOfWork;
    }

    public async Task<Relationship> ExecuteAsync(
        TenantId tenantId,
        ProjectId projectId,
        KnowledgeItemId sourceItemId,
        KnowledgeItemId targetItemId,
        string relationTypeCode,
        PrincipalId createdBy,
        CancellationToken ct = default,
        string? rationale = null,
        string? sourceReference = null,
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validTo = null,
        string? details = null,
        RelationshipId? replaces = null)
    {
        // Only active project members who can edit (not Viewers) may change the plan's structure.
        await ProjectWorkAuthorization.EnsureMemberAsync(_memberships, tenantId, projectId, createdBy, reviewerOnly: false, ct);

        var accepted = await _rules.CheckAsync(
            tenantId, projectId, new RelationshipDraft(sourceItemId, targetItemId, relationTypeCode, rationale, details, replaces), ct);

        var relationship = Relationship.Create(
            tenantId,
            projectId,
            sourceItemId,
            targetItemId,
            relationTypeCode,
            createdBy,
            rationale,
            sourceReference,
            validFrom,
            validTo,
            accepted.Details);

        await _relationships.AddAsync(relationship, ct);
        if (accepted.Replaced is { } replaced)
        {
            replaced.Revoke();
            await _audit.AddAsync(
                AuditRecord.Record(
                    tenantId,
                    createdBy,
                    RevokeRelationship.AuditAction,
                    "Relationship",
                    replaced.Id.Value.ToString(),
                    JsonSerializer.Serialize(new
                    {
                        projectId = projectId.Value,
                        sourceItemId = replaced.SourceItemId.Value,
                        targetItemId = replaced.TargetItemId.Value,
                        relationType = replaced.RelationTypeCode,
                        replacedBy = relationship.Id.Value,
                    })),
                ct);
        }
        await _unitOfWork.SaveChangesAsync(ct);

        return relationship;
    }
}
