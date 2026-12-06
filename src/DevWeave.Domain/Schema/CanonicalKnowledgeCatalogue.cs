using System.Security.Cryptography;
using System.Text;
using DevWeave.Domain.Knowledge;

namespace DevWeave.Domain.Schema;

/// <summary>
/// Platform-owned catalogue entries and JSON Schema documents for Knowledge-backed types: the Appendix A types, and
/// the core types that start with a template. Aggregate-mapped concepts are catalogue-only and must not receive schema
/// documents here.
/// </summary>
public static class CanonicalKnowledgeCatalogue
{
    public const string SchemaVersion = "1.0";
    public const string Owner = "platform";
    public static readonly DateTimeOffset SeededAt = new(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset CoreTypesSeededAt = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<KnowledgeTypeDefinition> Types { get; } =
    [
        Type("strategy.goal", "Business/product objective.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("strategy.assumption", "Assumption requiring validation.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("requirements.functional", "Observable functional behavior.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("requirements.nonfunctional", "Measurable quality or operational requirement.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("requirements.constraint", "Design, legal, technical, or business constraint.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("architecture.decision", "Architecture decision and rationale.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("architecture.component", "Logical or deployable component.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("architecture.interface", "Contract between components or systems.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("specification.technical", "Detailed technical specification.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("planning.work-item", "Planned unit of work.", KnowledgeStorageKind.WorkItemAggregate, Classification.Internal),
        Type("execution.activity-report", "Human or agent work summary.", KnowledgeStorageKind.ActivityAggregate, Classification.Internal),
        Type("verification.result", "Test or assessment result.", KnowledgeStorageKind.EvidenceAggregate, Classification.Internal),
        Type("governance.risk", "Uncertainty with impact.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Confidential),
        Type("delivery.release", "Release candidate or released state.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("delivery.deployment", "External deployment record.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("operation.incident", "Operational event or incident.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Confidential),
        Type("learning.lesson", "Educational explanation or retrospective.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        Type("experience.feedback", "User or stakeholder feedback.", KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal),
        CoreType("strategy.vision", "Whose problem the product solves, how, and its scope."),
        CoreType("strategy.persona", "A kind of person the design serves."),
        CoreType("governance.open-question", "Something that must be decided and has not been."),
        CoreType("domain.term", "A word with a precise meaning in this business."),
        CoreType("domain.entity", "A thing the product keeps data about."),
        CoreType("domain.business-rule", "A policy, limit or calculation the business imposes."),
        CoreType("domain.event", "Something that happened that other parts react to."),
        CoreType("behaviour.state-machine", "The lifecycle of one thing."),
        CoreType("behaviour.flow", "Steps over time between people and parts."),
        CoreType("experience.screen", "A page, view or terminal screen."),
        CoreType("architecture.external-system", "A system outside the product that it depends on."),
        CoreType("architecture.data-store", "Where data physically lives and its shape."),
        CoreType("architecture.node", "Where components run."),
        CoreType("security.role", "What a kind of user or system may do."),
        CoreType("verification.test-case", "A planned check that something works."),
        CoreType("delivery.environment", "A place the whole product runs for a purpose."),
    ];

    /// <summary>Version 1.0 schema documents of the types that existed before templates.</summary>
    public static IReadOnlyDictionary<string, string> SchemaDocuments { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["strategy.goal"] = ObjectSchema(
                ("statement", "string", true),
                ("rationale", "string", false),
                ("successMeasures", "array", false),
                ("owner", "string", false),
                ("targetDate", "string", false)),
            ["strategy.assumption"] = ObjectSchema(
                ("statement", "string", true),
                ("source", "string", false),
                ("confidence", "string", false),
                ("validationOwner", "string", false),
                ("dueDate", "string", false)),
            ["requirements.functional"] = """
                {
                  "$schema": "https://json-schema.org/draft/2020-12/schema",
                  "type": "object",
                  "additionalProperties": false,
                  "required": ["description", "acceptanceCriteria"],
                  "properties": {
                    "description": { "type": "string", "minLength": 1 },
                    "priority": { "type": "string" },
                    "rationale": { "type": "string" },
                    "acceptanceCriteria": {
                      "type": "array",
                      "minItems": 1,
                      "items": {
                        "type": "object",
                        "additionalProperties": false,
                        "required": ["id", "statement"],
                        "properties": {
                          "id": { "type": "string", "minLength": 1 },
                          "statement": { "type": "string", "minLength": 1 }
                        }
                      }
                    },
                    "source": { "type": "string" }
                  }
                }
                """,
            ["requirements.nonfunctional"] = """
                {
                  "$schema": "https://json-schema.org/draft/2020-12/schema",
                  "type": "object",
                  "additionalProperties": false,
                  "required": [
                    "statement",
                    "qualityAttribute",
                    "metric",
                    "target",
                    "condition",
                    "verificationMethod"
                  ],
                  "properties": {
                    "statement": { "type": "string", "minLength": 1 },
                    "qualityAttribute": { "type": "string", "minLength": 1 },
                    "metric": {
                      "type": "object",
                      "additionalProperties": false,
                      "required": ["name", "aggregation", "unit"],
                      "properties": {
                        "name": { "type": "string", "minLength": 1 },
                        "aggregation": { "type": "string", "minLength": 1 },
                        "unit": { "type": "string", "minLength": 1 }
                      }
                    },
                    "target": {
                      "type": "object",
                      "additionalProperties": false,
                      "required": ["operator", "value"],
                      "properties": {
                        "operator": {
                          "type": "string",
                          "enum": ["lt", "lte", "eq", "gte", "gt", "neq"]
                        },
                        "value": { "type": ["number", "string"] }
                      }
                    },
                    "condition": {
                      "type": "object",
                      "additionalProperties": false,
                      "required": ["workload", "environment"],
                      "properties": {
                        "workload": { "type": "string", "minLength": 1 },
                        "environment": { "type": "string", "minLength": 1 }
                      }
                    },
                    "verificationMethod": { "type": "string", "minLength": 1 },
                    "evidencePolicy": { "type": "string" },
                    "owner": { "type": "string" },
                    "rationale": { "type": "string" },
                    "source": { "type": "string" }
                  }
                }
                """,
            ["requirements.constraint"] = ObjectSchema(
                ("constraintType", "string", true),
                ("statement", "string", true),
                ("rationale", "string", false),
                ("scope", "string", false)),
            ["architecture.decision"] = ObjectSchema(
                ("context", "string", true),
                ("decision", "string", true),
                ("alternatives", "array", false),
                ("consequences", "array", false),
                ("status", "string", false)),
            ["architecture.component"] = ObjectSchema(
                ("name", "string", true),
                ("responsibility", "string", true),
                ("interfaces", "array", false),
                ("dependencies", "array", false),
                ("technologyReference", "string", false)),
            ["architecture.interface"] = ObjectSchema(
                ("protocol", "string", true),
                ("operations", "array", false),
                ("schemaReference", "string", false),
                ("version", "string", false),
                ("owner", "string", false)),
            ["specification.technical"] = ObjectSchema(
                ("purpose", "string", true),
                ("scope", "string", false),
                ("normativeContent", "string", true),
                ("references", "array", false)),
            ["governance.risk"] = ObjectSchema(
                ("description", "string", true),
                ("likelihood", "string", false),
                ("impact", "string", false),
                ("mitigation", "string", false),
                ("owner", "string", false),
                ("status", "string", false)),
            ["delivery.release"] = ObjectSchema(
                ("version", "string", true),
                ("scope", "string", false),
                ("approvalRefs", "array", false),
                ("releaseDate", "string", false),
                ("notesRef", "string", false)),
            ["delivery.deployment"] = ObjectSchema(
                ("releaseRef", "string", true),
                ("environment", "string", true),
                ("providerRef", "string", false),
                ("status", "string", false),
                ("timestamp", "string", false)),
            ["operation.incident"] = ObjectSchema(
                ("severity", "string", true),
                ("summary", "string", true),
                ("affectedService", "string", false),
                ("impact", "string", false),
                ("resolutionRef", "string", false)),
            ["learning.lesson"] = ObjectSchema(
                ("topic", "string", true),
                ("audience", "string", false),
                ("explanation", "string", true),
                ("learningObjectives", "array", false),
                ("sourceRefs", "array", false)),
            ["experience.feedback"] = ObjectSchema(
                ("source", "string", true),
                ("audience", "string", false),
                ("category", "string", false),
                ("summary", "string", true),
                ("disposition", "string", false),
                ("relatedItemRefs", "array", false)),
        };

    public static KnowledgeTypeDefinition? Find(string typeId) =>
        Types.FirstOrDefault(type => string.Equals(type.TypeId, typeId, StringComparison.Ordinal));

    public static SchemaDefinitionId StableSchemaId(string typeId) => StableSchemaId(typeId, SchemaVersion);

    public static SchemaDefinitionId StableSchemaId(string typeId, string version)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"devweave:canonical-schema:{typeId}:{version}"));
        Span<byte> guid = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guid);
        guid[6] = (byte)((guid[6] & 0x0F) | 0x40);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new SchemaDefinitionId(new Guid(guid));
    }

    public static readonly DateTimeOffset TemplatesSeededAt = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The schema document each template validates new items against. For a type that existed before templates it is
    /// version 1.1, built on top of the 1.0 document above: items keep the version they were created with, so 1.0 stays
    /// published for existing items while new items use 1.1. A core type's only document is its template's, version 1.0.
    /// </summary>
    public static IReadOnlyDictionary<string, string> TemplateSchemaDocuments { get; } =
        Templates.KnowledgeTemplates.All
            .ToDictionary(
                template => template.TypeId,
                template => SchemaDocuments.TryGetValue(template.TypeId, out var earlier)
                    ? Templates.KnowledgeTemplateSchema.Build(earlier, template)
                    : Templates.KnowledgeTemplateSchema.Build(template),
                StringComparer.Ordinal);

    public static IEnumerable<SchemaDefinition> PublishedSchemas()
    {
        foreach (var type in Types.Where(candidate => candidate.AllowsKnowledgeEnvelope))
        {
            if (!SchemaDocuments.TryGetValue(type.TypeId, out var document))
                continue;

            yield return SchemaDefinition.CreatePublishedSeed(
                StableSchemaId(type.TypeId),
                type.TypeId,
                SchemaVersion,
                Owner,
                type.Description,
                MinifyJson(document),
                SeededAt);
        }

        foreach (var type in Types.Where(candidate => candidate.AllowsKnowledgeEnvelope))
        {
            if (!TemplateSchemaDocuments.TryGetValue(type.TypeId, out var document))
                continue;

            var version = Templates.KnowledgeTemplates.Find(type.TypeId)!.Version;
            yield return SchemaDefinition.CreatePublishedSeed(
                StableSchemaId(type.TypeId, version),
                type.TypeId,
                version,
                Owner,
                type.Description,
                document,
                SchemaDocuments.ContainsKey(type.TypeId) ? TemplatesSeededAt : CoreTypesSeededAt);
        }
    }

    /// <summary>Orders schema versions numerically ("1.10" after "1.9"), part by part.</summary>
    public static int CompareVersions(string left, string right)
    {
        var a = left.Split('.');
        var b = right.Split('.');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length && int.TryParse(a[i], out var ai) ? ai : 0;
            var y = i < b.Length && int.TryParse(b[i], out var bi) ? bi : 0;
            if (x != y)
                return x.CompareTo(y);
        }
        return string.CompareOrdinal(left, right);
    }

    private static string MinifyJson(string document) =>
        string.Join(' ', document.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static KnowledgeTypeDefinition CoreType(string typeId, string description) =>
        Type(typeId, description, KnowledgeStorageKind.KnowledgeEnvelope, Classification.Internal, CoreTypesSeededAt);

    private static KnowledgeTypeDefinition Type(
        string typeId,
        string description,
        KnowledgeStorageKind storageKind,
        Classification defaultClassification,
        DateTimeOffset? seededAt = null) =>
        KnowledgeTypeDefinition.Create(
            typeId,
            Owner,
            description,
            storageKind,
            "independent-review-verification-currency",
            defaultClassification,
            isCanonical: true,
            migrationStrategy: storageKind == KnowledgeStorageKind.KnowledgeEnvelope
                ? "preserve-plan-star-aliases; prefer-canonical-for-new-items"
                : "map-to-existing-aggregate; do-not-duplicate-as-knowledge",
            seededAt ?? SeededAt);

    private static string ObjectSchema(params (string Name, string Type, bool Required)[] properties)
    {
        var required = properties.Where(p => p.Required).Select(p => $"\"{p.Name}\"").ToArray();
        var props = properties.Select(p =>
        {
            var typeJson = p.Type switch
            {
                "array" => """{ "type": "array", "items": { "type": "string" } }""",
                _ => $$"""{ "type": "{{p.Type}}"{{(p.Required && p.Type == "string" ? """, "minLength": 1""" : string.Empty)}} }""",
            };
            return $"\"{p.Name}\": {typeJson}";
        });

        return $$"""
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "type": "object",
              "additionalProperties": false,
              "required": [{{string.Join(", ", required)}}],
              "properties": {
                {{string.Join(",\n    ", props)}}
              }
            }
            """;
    }
}
