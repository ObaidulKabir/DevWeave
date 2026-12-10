using System.Text;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Schema;

namespace DevWeave.Application.Knowledge;

public sealed class AddRevision
{
    private readonly IKnowledgeItemRepository _items;
    private readonly IKnowledgeRevisionRepository _revisions;
    private readonly IPrincipalRepository _principals;
    private readonly ISchemaDefinitionRepository _schemas;
    private readonly IPayloadValidator _payloadValidator;
    private readonly IContentInspector _inspector;
    private readonly IProjectMembershipRepository _memberships;
    private readonly IUnitOfWork _unitOfWork;

    public AddRevision(
        IKnowledgeItemRepository items,
        IKnowledgeRevisionRepository revisions,
        IPrincipalRepository principals,
        ISchemaDefinitionRepository schemas,
        IPayloadValidator payloadValidator,
        IContentInspector inspector,
        IProjectMembershipRepository memberships,
        IUnitOfWork unitOfWork)
    {
        _memberships = memberships;
        _items = items;
        _revisions = revisions;
        _principals = principals;
        _schemas = schemas;
        _payloadValidator = payloadValidator;
        _inspector = inspector;
        _unitOfWork = unitOfWork;
    }

    public async Task<KnowledgeRevision> ExecuteAsync(
        TenantId tenantId,
        KnowledgeItemId itemId,
        int expectedCurrentRevisionNumber,
        string schemaVersion,
        string content,
        PrincipalId actor,
        string reason,
        string? sourceReference,
        KnowledgeRevisionId? supersededRevisionId,
        CancellationToken ct = default,
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validTo = null,
        bool migrateSchema = false)
    {
        var item = await _items.GetByIdAsync(tenantId, itemId, ct)
            ?? throw new NotFoundException($"Knowledge item '{itemId}' was not found within tenant '{tenantId}'.");

        // Deny-by-default: provenance actor must resolve inside the tenant (KNW-013, REV-002).
        var principal = await _principals.GetByIdAsync(tenantId, actor, ct)
            ?? throw new NotFoundException($"Principal '{actor}' was not found within tenant '{tenantId}'.");

        // Only active project members who can edit (not Viewers) may revise the project's knowledge.
        await ProjectWorkAuthorization.EnsureMemberAsync(_memberships, tenantId, item.ProjectId, actor, reviewerOnly: false, ct);

        // A revision uses the item's pinned schema unless the caller is deliberately moving the item
        // onto another active version of the same type. The payload is checked against the schema
        // that will be recorded, and earlier revisions keep the version they were written with.
        var migrating = migrateSchema
            && !string.Equals(schemaVersion, item.SchemaVersion, StringComparison.Ordinal);
        if (!migrating && !string.Equals(schemaVersion, item.SchemaVersion, StringComparison.Ordinal))
            throw new SchemaVersionMismatchException(
                $"Revision schema version '{schemaVersion}' does not match the item's pinned version '{item.SchemaVersion}'.");

        var targetVersion = migrating ? schemaVersion.Trim() : item.SchemaVersion;
        var schema = await _schemas.FindAsync(item.TypeId, targetVersion, ct);
        if (schema is null || !schema.IsActive)
            throw new NotFoundException($"No active schema '{item.TypeId}' version '{targetVersion}' is registered.");

        // Shared content policy (SRS 7.7, ART-008, AC-09): every ingress path runs the same inspection,
        // so secret material is never persisted and source-code-bearing content — including code text
        // mislabelled as Text/StructuredData, patches/diffs and code-bearing transcripts — is refused
        // before it can enter the canonical knowledge store. Revision content has no quarantine state,
        // so any non-Allow verdict is rejected outright (deny-by-default).
        var inspection = await _inspector.InspectAsync(
            string.Empty, "application/json", Encoding.UTF8.GetBytes(content), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException(
                $"Revision content for knowledge item '{itemId}' was rejected by the content policy.",
                inspection.Reasons);

        // KNW-004: the typed payload must conform to the registered JSON Schema.
        var issues = _payloadValidator.Validate(content, schema.Document);
        if (issues.Count > 0)
            throw new PayloadValidationException(issues);

        try
        {
            if (migrating)
                item.AdoptSchema(targetVersion);

            var revision = item.AddRevision(
                targetVersion,
                content,
                principal.Id,
                reason,
                sourceReference,
                supersededRevisionId,
                expectedCurrentRevisionNumber,
                validFrom,
                validTo);

            await _revisions.AddAsync(revision, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            return revision;
        }
        catch (StaleRevisionException ex)
        {
            throw new ConflictException(ex.Message);
        }
        catch (ArgumentException ex)
        {
            throw new ConflictException(ex.Message);
        }
    }
}