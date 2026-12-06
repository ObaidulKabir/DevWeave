using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using DevWeave.Domain.Schema.Templates;

namespace DevWeave.Application.Relations;

/// <summary>
/// A relationship somebody wants to record. <see cref="Details"/> is a JSON object of the relation's own fields.
/// <see cref="Replaces"/> names a relationship between the same two items that this one corrects.
/// </summary>
public sealed record RelationshipDraft(
    KnowledgeItemId SourceItemId,
    KnowledgeItemId TargetItemId,
    string RelationTypeCode,
    string? Rationale = null,
    string? Details = null,
    RelationshipId? Replaces = null);

/// <summary>A draft that may be recorded: its two items, its details as they are stored, and what it replaces.</summary>
public sealed record CheckedRelationship(KnowledgeItem Source, KnowledgeItem Target, string? Details, Relationship? Replaced);

/// <summary>
/// What must hold for a relationship to exist. A person connecting two items, the first plan and an agent's proposal are
/// all checked here, so something an agent may propose is something a person can accept.
/// </summary>
public sealed class RelationshipRules(
    IRelationshipRepository relationships,
    IRelationTypeRepository relationTypes,
    IKnowledgeItemRepository items,
    IPayloadValidator payloads,
    IContentInspector inspector)
{
    public async Task<CheckedRelationship> CheckAsync(TenantId tenant, ProjectId project, RelationshipDraft draft,
        CancellationToken ct = default)
    {
        var code = draft.RelationTypeCode;

        // BR-007: an unknown relation type is rejected outright.
        var type = await relationTypes.GetByCodeAsync(code, ct)
            ?? throw new RelationTypeMismatchException("unknown-relation-type", $"Relation type '{code}' is not registered.");
        if (!type.IsActive)
            throw new RelationTypeMismatchException("relation-type-not-active", $"Relation type '{code}' is not active.");

        // Deny-by-default: an item from another tenant is indistinguishable from a missing one.
        var source = await items.GetByIdAsync(tenant, draft.SourceItemId, ct)
            ?? throw new NotFoundException($"Knowledge item '{draft.SourceItemId}' was not found within tenant '{tenant}'.");
        var target = await items.GetByIdAsync(tenant, draft.TargetItemId, ct)
            ?? throw new NotFoundException($"Knowledge item '{draft.TargetItemId}' was not found within tenant '{tenant}'.");

        // REL-007: no cross-project edges (same tenant, different ProjectId is rejected by default).
        if (source.ProjectId != project || target.ProjectId != project)
            throw new CrossProjectReferenceException(
                "Relationships are confined to a single project; source and target must both belong to the routed project.");

        // REL-002/SCH-007: validate the endpoint knowledge types against the registry rules.
        if (!type.Accepts(source.TypeId, target.TypeId))
            throw new RelationTypeMismatchException(
                "endpoint-type-not-allowed",
                RelationRefusal.Describe(await relationTypes.ListActiveAsync(ct), code, source.TypeId, target.TypeId));
        if (source.Id == target.Id && !CanConnectToItself(code))
            throw new RelationTypeMismatchException("self-relationship", SelfRefusal(code));

        var details = CleanDetails(code, draft.Details);
        var replaced = draft.Replaces is null ? null : await RequireReplaceableAsync(tenant, project, draft, ct);

        // Revoked edges never count, and neither does the one this would replace.
        var fromSource = Others(await relationships.ListOutgoingAsync(tenant, source.Id, ct), code, replaced);
        var toTarget = Others(await relationships.ListIncomingAsync(tenant, target.Id, ct), code, replaced);
        var reversed = type.Direction == RelationDirection.Bidirectional
            ? Others(await relationships.ListOutgoingAsync(tenant, target.Id, ct), code, replaced).Where(edge => edge.TargetItemId == source.Id)
            : [];
        var same = fromSource.Where(edge => edge.TargetItemId == target.Id).Concat(reversed)
            .FirstOrDefault(edge => !CanRepeat(code) || SameDetails(edge.Details, details));
        if (same is not null)
            throw new RelationTypeMismatchException("duplicate-relationship",
                $"{source.Key} {RelationPhrases.Phrase(code)} {target.Key} is already recorded (relationship {same.Id.Value}). " +
                "To change what it says, send that id as replacesRelationshipId.");
        EnforceCardinality(type, fromSource, toTarget);

        if (replaced is not null && replaced.SourceItemId == source.Id && replaced.RelationTypeCode == code &&
            SameDetails(replaced.Details, details) && string.Equals(replaced.Rationale, Blank(draft.Rationale), StringComparison.Ordinal))
            throw new RelationTypeMismatchException("nothing-to-change", "The relationship already says exactly this.");

        await InspectAsync(draft.Rationale, details, ct);
        return new CheckedRelationship(source, target, details, replaced);
    }

    /// <summary>
    /// The details as they are stored: without fields that were left empty, and null when nothing is left. A detail the
    /// relation does not have, or a value of the wrong kind, is refused with what it could be.
    /// </summary>
    public string? CleanDetails(string code, string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
            return null;
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(details);
        }
        catch (JsonException)
        {
            throw Invalid("details", "Must be a JSON object, such as {\"mode\": \"async\"}.");
        }
        if (parsed is null)
            return null;
        if (parsed is not JsonObject values)
            throw Invalid("details", "Must be a JSON object, such as {\"mode\": \"async\"}.");

        foreach (var empty in values.Where(entry => IsEmpty(entry.Value)).Select(entry => entry.Key).ToArray())
            values.Remove(empty);
        if (values.Count == 0)
            return null;

        var fields = RelationDetails.FieldsOf(code);
        var unknown = values.Select(entry => entry.Key).Where(name => fields.All(field => field.Name != name)).ToArray();
        if (unknown.Length > 0)
            throw Invalid($"details.{unknown[0]}", fields.Count == 0
                ? $"Relation type '{code}' has no details."
                : $"Relation type '{code}' has no such detail. It can have: {string.Join(", ", fields.Select(field => field.Name))}.");

        var text = values.ToJsonString();
        if (text.Length > RelationDetails.MaxLength)
            throw Invalid("details", $"Cannot exceed {RelationDetails.MaxLength} characters.");
        var issues = payloads.Validate(text, RelationDetails.SchemaOf(code)!);
        if (issues.Count > 0)
        {
            // The validator also reports that the object as a whole did not match, which says nothing more.
            var explained = issues.Where(issue => issue.Path != "$").Select(issue => Explain(issue, fields)).DistinctBy(issue => issue.Path).ToList();
            throw explained.Count > 0 ? new PayloadValidationException(explained) : Invalid("details", issues[0].Message);
        }
        return text;
    }

    /// <summary>
    /// Whether an item may have this relation with itself. Of the platform's relations only a link between entities can
    /// mean something that way: an employee manages other employees.
    /// </summary>
    public static bool CanConnectToItself(string code) =>
        RelationCatalogue.Find(code) is null or { Code: RelationTypeCodes.AssociatesWith };

    public static string SelfRefusal(string code) =>
        $"Relation type '{code}' cannot connect an item to itself. Only {RelationTypeCodes.AssociatesWith} can.";

    /// <summary>
    /// Whether the same two items may have this relation more than once, as long as the details differ. An order has a
    /// delivery address and a billing address.
    /// </summary>
    public static bool CanRepeat(string code) => string.Equals(code, RelationTypeCodes.AssociatesWith, StringComparison.Ordinal);

    public static bool SameDetails(string? left, string? right) =>
        left is null || right is null ? left == right : JsonNode.DeepEquals(JsonNode.Parse(left), JsonNode.Parse(right));

    private async Task<Relationship> RequireReplaceableAsync(TenantId tenant, ProjectId project, RelationshipDraft draft, CancellationToken ct)
    {
        var replaced = await relationships.GetByIdAsync(tenant, draft.Replaces!, ct);
        if (replaced is null || replaced.ProjectId != project)
            throw new NotFoundException("The relationship to replace was not found in this project.");
        if (replaced.Status != RelationshipStatus.Active)
            throw new RelationTypeMismatchException("replaced-relationship-revoked", "The relationship to replace has already been removed.");
        var sameItems = (replaced.SourceItemId == draft.SourceItemId && replaced.TargetItemId == draft.TargetItemId) ||
                        (replaced.SourceItemId == draft.TargetItemId && replaced.TargetItemId == draft.SourceItemId);
        if (!sameItems)
            throw new RelationTypeMismatchException("replaces-other-items", "A relationship can only replace one between the same two items.");
        return replaced;
    }

    private static List<Relationship> Others(IReadOnlyList<Relationship> edges, string code, Relationship? replaced) =>
        edges.Where(edge => edge.Status == RelationshipStatus.Active && edge.RelationTypeCode == code && edge.Id != replaced?.Id).ToList();

    private static void EnforceCardinality(RelationType type, List<Relationship> fromSource, List<Relationship> toTarget)
    {
        if (type.Cardinality == RelationCardinality.OneToOne && (fromSource.Count > 0 || toTarget.Count > 0))
            throw new RelationTypeMismatchException(
                "cardinality-violation",
                $"Relation type '{type.Code}' allows each item at most one edge.");

        if (type.Cardinality == RelationCardinality.OneToMany && toTarget.Count > 0)
            throw new RelationTypeMismatchException(
                "cardinality-violation",
                $"Relation type '{type.Code}' allows a target at most one incoming edge.");
    }

    private async Task InspectAsync(string? rationale, string? details, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rationale) && details is null)
            return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { rationale, details }));
        var inspection = await inspector.InspectAsync("", "application/json", bytes, ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException("The relationship was rejected by content policy.", inspection.Reasons);
    }

    private static bool IsEmpty(JsonNode? value) => value switch
    {
        null => true,
        JsonArray list => list.Count == 0,
        JsonValue single => single.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text),
        _ => false,
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The validator reports a rule; whoever asked needs to know what the value could be.</summary>
    private static SchemaValidationIssue Explain(SchemaValidationIssue issue, IReadOnlyList<TemplateField> fields)
    {
        var name = issue.Path.Trim('/').Split('/')[0];
        var expected = fields.FirstOrDefault(field => field.Name == name) is not { } field
            ? issue.Message
            : field.Input switch
            {
                TemplateInput.Choice => $"Must be one of: {string.Join(", ", field.Choices!)}.",
                TemplateInput.List when field.Choices is { } choices => $"Must be a list of: {string.Join(", ", choices)}, each at most once.",
                TemplateInput.List => "Must be a list of texts.",
                TemplateInput.Number => "Must be a number.",
                TemplateInput.YesNo => "Must be true or false.",
                _ => "Must be a text.",
            };
        return new SchemaValidationIssue($"details.{name}", expected);
    }

    private static PayloadValidationException Invalid(string path, string message) => new([new SchemaValidationIssue(path, message)]);
}
