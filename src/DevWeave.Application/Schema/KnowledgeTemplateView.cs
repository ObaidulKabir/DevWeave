using System.Text.Json.Nodes;
using DevWeave.Application.Abstractions;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using DevWeave.Domain.Schema.Templates;

namespace DevWeave.Application.Schema;

/// <summary>
/// A type's template as people and agents read it: what the type is for, its fields with help and examples, the
/// shared facets, a checklist, typical relations, readiness and a worked example, plus the JSON Schema new items are
/// validated against. Studio and MCP serve the same shape.
/// </summary>
public static class KnowledgeTemplateView
{
    public const string VersionNote =
        "An item keeps its type. A revision uses the schema version the item is pinned to. " +
        "A person can move the item onto a newer active schema of that same type; the new revision is checked " +
        "against that schema, and earlier revisions keep the schema version they were written with. " +
        "Create new items with this schemaVersion.";

    public static object Project(KnowledgeTemplate template) => new
    {
        typeId = template.TypeId,
        schemaVersion = template.Version,
        name = template.Name,
        category = template.Category,
        keyPrefix = template.KeyPrefix,
        useFor = template.UseFor,
        notFor = template.NotFor,
        fields = template.Fields.Select(Field).ToArray(),
        facets = KnowledgeFacets.Fields.Select(Field).ToArray(),
        checklist = template.Checklist,
        typicalRelations = template.Relations.Select(relation => new
        {
            code = relation.Code,
            direction = relation.Direction,
            // How it reads from this type's side: "satisfies" when outgoing, "is verified by" when incoming.
            phrase = relation.Direction == "outgoing" ? RelationPhrases.Phrase(relation.Code) : RelationPhrases.Inverse(relation.Code),
            with = relation.With,
            why = relation.Why,
        }).ToArray(),
        readyToDecide = template.ReadyToDecide,
        readyToBuild = template.ReadyToBuild,
        example = JsonNode.Parse(template.Example),
        contentSchema = CanonicalKnowledgeCatalogue.TemplateSchemaDocuments.TryGetValue(template.TypeId, out var schema)
            ? JsonNode.Parse(schema)
            : null,
        note = VersionNote,
    };

    /// <summary>The template for a type, or a not-found error naming the types that have one.</summary>
    public static KnowledgeTemplate Require(string typeId) =>
        KnowledgeTemplates.Find(typeId?.Trim() ?? "")
        ?? throw new NotFoundException(
            $"No template for '{typeId}'. Templates exist for: {string.Join(", ", KnowledgeTemplates.All.Select(t => t.TypeId))}.");

    /// <summary>
    /// The template that describes this schema's type, or null when there is none. A type an installation registered
    /// itself is not described by a platform template of the same name.
    /// </summary>
    public static KnowledgeTemplate? For(SchemaDefinition schema) =>
        schema.Id == CanonicalKnowledgeCatalogue.StableSchemaId(schema.Namespace, schema.Version)
            ? KnowledgeTemplates.Find(schema.Namespace)
            : null;

    /// <summary>Whether <paramref name="version"/> is the newest active version among <paramref name="versions"/> of one type.</summary>
    public static bool IsLatest(string version, IEnumerable<string> versions) =>
        versions.All(other => CanonicalKnowledgeCatalogue.CompareVersions(version, other) >= 0);

    /// <summary>One field as a form or an agent reads it. A relation lists its details in the same shape.</summary>
    public static object Field(TemplateField field) => new
    {
        name = field.Name,
        label = field.Label,
        help = field.Help,
        input = char.ToLowerInvariant(field.Input.ToString()[0]) + field.Input.ToString()[1..],
        required = field.Required,
        example = field.Example?.DeepClone(),
        choices = field.Choices,
        columns = field.Columns?.Select(Field).ToArray(),
    };
}
