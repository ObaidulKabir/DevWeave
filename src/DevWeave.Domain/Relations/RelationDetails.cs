using System.Text.Json.Nodes;
using DevWeave.Domain.Schema.Templates;
using static DevWeave.Domain.Relations.RelationTypeCodes;
using static DevWeave.Domain.Schema.Templates.TemplateInput;
using static DevWeave.Domain.Schema.Templates.TemplateParts;

namespace DevWeave.Domain.Relations;

/// <summary>
/// What a relationship can say beyond its two ends: whether a call waits for the answer, who reads which data, which
/// acceptance criteria a test covers. Every detail is optional, and a relation that is not listed here has none. Studio
/// draws its form from these fields, agents read them with the relation, and a relationship is checked against the JSON
/// Schema made from them.
/// </summary>
public static class RelationDetails
{
    /// <summary>The longest JSON text one relationship's details may be.</summary>
    public const int MaxLength = 4000;

    private static readonly Dictionary<string, IReadOnlyList<TemplateField>> Fields = new(StringComparer.Ordinal)
    {
        [ContributesTo] =
        [
            F("measure", "Measure it moves", "Which measure of the goal this changes, and by how much if you know.", Text,
                "Orders placed without a phone call: from 10% to 60%"),
        ],
        [AssociatesWith] =
        [
            F("multiplicity", "How many", "Read from the first item to the second: one customer has many orders is one-to-many.", Choice,
                "one-to-many", choices: ["one-to-one", "one-to-many", "many-to-one", "many-to-many"]),
            F("sourceRole", "What the first item is", "The part the first item plays in this link.", Text, "customer"),
            F("targetRole", "What the second item is", "The part the second item plays in this link.", Text, "orders they placed"),
        ],
        [DependsOn] =
        [
            F("strength", "How strongly", "blocks: nothing can start without it. needs: it must exist before this is finished. prefers: better with it.",
                Choice, "needs", choices: ["blocks", "needs", "prefers"]),
        ],
        [Triggers] =
        [
            F("condition", "When", "What must be true for it to start.", Text, "The payment was confirmed"),
            F("schedule", "Schedule", "When it starts by itself, if it runs on a schedule.", Text, "Every night at 02:00"),
        ],
        [ParticipatesIn] =
        [
            F("role", "Role in the flow", "What it does there.", Text, "Approves the refund"),
        ],
        [Writes] =
        [
            F("operations", "What it does to the data", "Every kind of change it makes.", List, A("create", "update"),
                choices: ["create", "update", "delete"]),
            F("sourceOfTruth", "Holds the correct value", "Yes when others must accept what this one writes.", YesNo, true),
        ],
        [FlowsTo] =
        [
            F("frequency", "How often", "How often data moves, or what makes it move.", Text, "Within a minute of every change"),
            F("format", "Format", "What the data looks like on the way.", Text, "JSON events"),
        ],
        [Uses] =
        [
            F("purpose", "What for", "Why it calls the other one.", Text, "Takes the card payment"),
            F("protocol", "Protocol", "How they talk.", Text, "HTTPS, JSON"),
            F("mode", "Kind of call", "sync: it waits for the answer. async: it carries on and is told later.", Choice,
                "sync", choices: ["sync", "async"]),
        ],
        [RunsOn] =
        [
            F("environment", "Environment", "Which environment this is true for, if not all.", Text, "Production"),
            F("instances", "How many copies", "How many run there.", Number, 2),
        ],
        [Grants] =
        [
            F("actions", "What they may do", "The actions this role allows there.", List, A("view", "approve")),
            F("condition", "Only when", "A limit on the access.", Text, "Only orders of their own shop"),
        ],
        [Verifies] =
        [
            F("criteria", "What it checks", "The acceptance criteria this test covers, when it does not cover all of them.", List,
                A("A second order with the same request key is refused")),
        ],
        [Validates] =
        [
            F("outcome", "Outcome", "Whether it confirms the other item or speaks against it.", Choice, "confirms",
                choices: ["confirms", "refutes"]),
        ],
    };

    private static readonly Dictionary<string, string> Schemas = Fields.ToDictionary(
        entry => entry.Key,
        entry => KnowledgeTemplateSchema.ObjectOf(entry.Value).ToJsonString(),
        StringComparer.Ordinal);

    /// <summary>Every relation code that has details.</summary>
    public static IReadOnlyCollection<string> Codes => Fields.Keys;

    /// <summary>The details a relation can have; empty for one that has none, or that an installation registered itself.</summary>
    public static IReadOnlyList<TemplateField> FieldsOf(string code) => Fields.GetValueOrDefault(code) ?? [];

    /// <summary>The JSON Schema a relationship's details must satisfy, or null when the relation has none.</summary>
    public static string? SchemaOf(string code) => Schemas.GetValueOrDefault(code);

    /// <summary>The details in one line, such as "Protocol: HTTPS, JSON; Kind of call: async". Null when there are none.</summary>
    public static string? Describe(string code, string? details)
    {
        if (details is null || JsonNode.Parse(details) is not JsonObject values || values.Count == 0)
            return null;
        // In the order the relation lists them; the database does not keep the order they were written in.
        var known = FieldsOf(code).Where(field => values.ContainsKey(field.Name)).Select(field => (field.Label, Value: values[field.Name]));
        var parts = known.Select(entry => $"{entry.Label}: {Say(entry.Value)}").ToArray();
        return parts.Length == 0 ? null : string.Join("; ", parts);
    }

    private static string Say(JsonNode? value) => value switch
    {
        JsonArray list => string.Join(", ", list.Select(Say)),
        JsonValue single when single.TryGetValue<bool>(out var yes) => yes ? "yes" : "no",
        null => "",
        _ => value.ToString(),
    };
}
