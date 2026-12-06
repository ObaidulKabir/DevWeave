using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Schema;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema.Templates;

namespace DevWeave.Mcp.Protocol;

/// <summary>
/// The design catalogue as MCP resources and prompts, so any MCP client can browse it natively: the catalogue
/// overview, the relations and each type's template as readable resources, and prompts that describe a whole
/// application, or write or review one item from its template. The catalogue is platform-wide and holds no tenant data, so every caller that may open the project's
/// MCP endpoint may read it.
/// </summary>
public static class McpCatalogue
{
    public const string CatalogueUri = "devweave://catalogue";
    public const string TemplateUriPrefix = "devweave://templates/";
    public const string RelationsUri = "devweave://relations";
    public const string DescribePrompt = "describe_application";
    public const string DraftPrompt = "draft_knowledge_item";
    public const string ReviewPrompt = "review_knowledge_item";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static object ListResources() => new
    {
        resources = new[]
            {
                new
                {
                    uri = CatalogueUri,
                    name = "Design catalogue",
                    description = "Every Knowledge type that has a template: its name, category, what it is for, its key prefix and the schema version new items use.",
                    mimeType = "application/json",
                },
                new
                {
                    uri = RelationsUri,
                    name = "Relations",
                    description = "Every relation a design can use: how it reads from each end, what it means and which types it may connect.",
                    mimeType = "application/json",
                },
            }
            .Concat(KnowledgeTemplates.All.Select(template => new
            {
                uri = TemplateUriPrefix + template.TypeId,
                name = $"{template.Name} template",
                description = template.UseFor,
                mimeType = "application/json",
            }))
            .ToArray(),
        cacheScope = "public",
        resultType = "complete",
        ttlMs = 0,
    };

    public static object ReadResource(string uri)
    {
        object body;
        if (string.Equals(uri, CatalogueUri, StringComparison.Ordinal))
        {
            body = new
            {
                types = KnowledgeTemplates.All.Select(template => new
                {
                    typeId = template.TypeId,
                    name = template.Name,
                    category = template.Category,
                    keyPrefix = template.KeyPrefix,
                    useFor = template.UseFor,
                    notFor = template.NotFor,
                    schemaVersion = template.Version,
                    template = TemplateUriPrefix + template.TypeId,
                }).ToArray(),
                relations = RelationsUri,
                note = "Read a type's template (or call get_template) before writing an item of that type. " +
                       "Types without a template are listed by list_schemas.",
            };
        }
        else if (string.Equals(uri, RelationsUri, StringComparison.Ordinal))
        {
            body = new
            {
                relations = OfferedRelations.Select(relation => new
                {
                    code = relation.Code,
                    group = relation.Group,
                    phrase = relation.Phrase,
                    inversePhrase = relation.Inverse,
                    meaning = relation.Meaning,
                    from = TemplatedTypes(relation.Sources),
                    to = TemplatedTypes(relation.Targets),
                    withinFamily = relation.WithinFamily,
                    details = relation.Details.Select(KnowledgeTemplateView.Field).ToArray(),
                }).ToArray(),
                note = "An empty from or to means any type. withinFamily means both types share the part before the dot. " +
                       "details are the fields a relation of that kind can carry; all are optional. " +
                       "Use the most specific relation that is true. Relations this installation added itself are listed by list_relation_types.",
            };
        }
        else if (uri.StartsWith(TemplateUriPrefix, StringComparison.Ordinal))
        {
            var typeId = uri[TemplateUriPrefix.Length..];
            body = KnowledgeTemplateView.Project(KnowledgeTemplateView.Require(typeId));
        }
        else
        {
            throw new NotFoundException(
                $"No resource '{uri}'. Resources: {CatalogueUri}, {RelationsUri} and {TemplateUriPrefix}{{typeId}}; resources/list names them all.");
        }

        return new
        {
            contents = new[] { new { uri, mimeType = "application/json", text = JsonSerializer.Serialize(body, Json) } },
        };
    }

    public static object ListPrompts() => new
    {
        prompts = new object[]
        {
            new
            {
                name = DescribePrompt,
                description = "Describe a whole application from an idea as Knowledge items and relations, ready to submit with propose_initial_plan.",
                arguments = new object[]
                {
                    new { name = "idea", description = "The application, in your own words: what it is, who it is for and anything already decided.", required = true },
                },
            },
            new
            {
                name = DraftPrompt,
                description = "Write one Knowledge item of a type from an idea, following that type's template, ready to submit with propose_initial_plan or propose_plan_expansion.",
                arguments = new object[]
                {
                    new { name = "typeId", description = "The Knowledge type, for example requirements.functional (see devweave://catalogue).", required = true },
                    new { name = "idea", description = "What the item should say, in your own words.", required = true },
                },
            },
            new
            {
                name = ReviewPrompt,
                description = "Check an item's content against its type's checklist and readiness before you propose it, and list what is missing.",
                arguments = new object[]
                {
                    new { name = "typeId", description = "The item's Knowledge type.", required = true },
                    new { name = "content", description = "The item's content as JSON.", required = true },
                },
            },
        },
        cacheScope = "public",
        resultType = "complete",
        ttlMs = 0,
    };

    public static object GetPrompt(string name, IReadOnlyDictionary<string, string> arguments)
    {
        string Arg(string key) =>
            arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value.Trim()
                : throw new ArgumentException($"Prompt '{name}' needs the argument '{key}'.");

        return name switch
        {
            DescribePrompt => Prompt("Describe an application from an idea", DescribeText(Arg("idea"))),
            DraftPrompt => Prompt(
                $"Write a {Require(Arg("typeId")).Name} from an idea",
                DraftText(Require(Arg("typeId")), Arg("idea"))),
            ReviewPrompt => Prompt(
                $"Review a {Require(Arg("typeId")).Name} against its template",
                ReviewText(Require(Arg("typeId")), Arg("content"))),
            _ => throw new NotFoundException($"No prompt '{name}'. Prompts: {DescribePrompt}, {DraftPrompt}, {ReviewPrompt}."),
        };
    }

    private static KnowledgeTemplate Require(string typeId) => KnowledgeTemplateView.Require(typeId);

    private static object Prompt(string description, string text) => new
    {
        description,
        messages = new[] { new { role = "user", content = new { type = "text", text } } },
    };

    private static IEnumerable<RelationDefinition> OfferedRelations => RelationCatalogue.All.Where(relation => relation.Offered);

    /// <summary>The types a rule names that have a template; the earlier plan.* and design.* names are for existing projects.</summary>
    private static string[] TemplatedTypes(IReadOnlyList<string> typeIds) =>
        typeIds.Where(typeId => KnowledgeTemplates.Find(typeId) is not null).ToArray();

    private static string DescribeText(string idea)
    {
        var text = new StringBuilder();
        text.AppendLine("Describe this application in DevWeave, so that a person can decide from it and an agent can build from it without asking what was meant.");
        text.AppendLine();
        text.AppendLine($"The application: {idea}");
        text.AppendLine();
        text.AppendLine("Work through the areas in this order, because each one builds on those before it. Read a type's template with get_template before writing the first item of that type. Use only the types the application needs.");
        text.AppendLine();
        foreach (var category in KnowledgeTemplates.All.GroupBy(template => template.Category))
        {
            text.AppendLine($"{category.Key}:");
            foreach (var template in category)
                text.AppendLine($"- {template.Name} ({template.TypeId}, keys {template.KeyPrefix}-...): {template.UseFor}");
            text.AppendLine();
        }
        text.AppendLine("Connect the items as you go, with the most specific relation that is true. A relation is refused when its ends do not fit, and the refusal names the ones that would.");
        text.AppendLine();
        foreach (var group in OfferedRelations.GroupBy(relation => relation.Group))
            text.AppendLine($"{group.Key}: {string.Join(" ", group.Select(relation => $"{relation.Code} - {relation.Meaning}"))}");
        text.AppendLine();
        text.AppendLine("Some relations carry details. Give the ones you know, and a rationale where the two items do not make the relation obvious: " +
                        string.Join("; ", OfferedRelations.Where(relation => relation.Details.Count > 0)
                            .Select(relation => $"{relation.Code} ({string.Join(", ", relation.Details.Select(detail => detail.Name))})")) +
                        ". list_relation_types explains each one.");
        text.AppendLine();
        text.AppendLine("Do not invent facts. What the idea does not say and only the owner can answer becomes an open question; what you take to be true becomes an assumption, with the items that rely on it based_on it.");
        text.AppendLine();
        text.AppendLine("Before you submit, check that:");
        text.AppendLine("- every goal has requirements that contribute to it, and every persona is served by something;");
        text.AppendLine("- every functional requirement has testable criteria and a priority, is satisfied by a part of the design, and is verified by a test case;");
        text.AppendLine("- every entity is stored somewhere, and something reads or writes it;");
        text.AppendLine("- every screen has a role that may use it, and every component runs on something;");
        text.AppendLine("- every significant choice is a decision that says what it governs, and every risk that matters has something that mitigates it.");
        text.AppendLine("Say which of these are not met yet, and why.");
        text.AppendLine();
        text.AppendLine("Submit everything in one propose_initial_plan, within the limits that tool states, with the product vision as the single outline root. The outline says where an item sits in the plan; relations say how items are connected. Add work items that each deliver and check one piece. Then tell the owner to review it in Studio under Plan import. If the project already has an outline, propose_plan_expansion adds one child at a time instead, and propose_relations connects items that already exist.");
        return text.ToString();
    }

    private static string DraftText(KnowledgeTemplate template, string idea)
    {
        var text = new StringBuilder();
        text.AppendLine($"Write one DevWeave Knowledge item of type \"{template.Name}\" ({template.TypeId}, schema version {template.Version}).");
        text.AppendLine();
        text.AppendLine($"The idea: {idea}");
        text.AppendLine();
        text.AppendLine($"Use this type for: {template.UseFor}");
        text.AppendLine($"Not for: {template.NotFor} If the idea fits that better, say which type to use instead and stop.");
        text.AppendLine();
        AppendGuidance(text, template);
        text.AppendLine("Worked example:");
        text.AppendLine("```json");
        text.AppendLine(template.Example.Trim());
        text.AppendLine("```");
        text.AppendLine();
        text.AppendLine("Write the content as one JSON object with only the properties above, so it satisfies the type's schema. " +
                        "Do not invent facts: where the idea does not say, leave an optional field out and list the question that would settle it.");
        text.AppendLine("Then check it against \"A good one\" and \"Ready to decide when\", and say which points it does not meet yet.");
        text.AppendLine($"Submit it with propose_initial_plan when the outline is empty, or propose_plan_expansion under a reviewed parent, using typeId {template.TypeId} and schemaVersion {template.Version}. " +
                        "content is the JSON-encoded string of the object. Add the relations listed under \"Usually connected\" where the other item exists: in the same bundle, or with propose_relations for items already in the project.");
        return text.ToString();
    }

    private static string ReviewText(KnowledgeTemplate template, string content)
    {
        var text = new StringBuilder();
        text.AppendLine($"Review this DevWeave Knowledge item of type \"{template.Name}\" ({template.TypeId}) against its template before it is proposed.");
        text.AppendLine();
        text.AppendLine("Content:");
        text.AppendLine("```json");
        text.AppendLine(content);
        text.AppendLine("```");
        text.AppendLine();
        AppendGuidance(text, template);
        text.AppendLine("For each point under \"A good one\", \"Ready to decide when\" and \"Ready to build when\", say met, not met, or cannot tell from the content alone " +
                        "(points about relations need the item's relations), naming the field concerned.");
        text.AppendLine("For each point not met, suggest the change, or the question for the owner when only they can answer. Do not invent facts.");
        text.AppendLine("Finally say whether the content uses only the fields listed above; any other property is refused when it is saved.");
        return text.ToString();
    }

    private static void AppendGuidance(StringBuilder text, KnowledgeTemplate template)
    {
        text.AppendLine("Fields (* = required):");
        foreach (var field in template.Fields)
            AppendField(text, field, "- ");
        text.AppendLine("- facets: optional, under \"facets\". Facts for weighing this item against others:");
        foreach (var facet in KnowledgeFacets.Fields)
            AppendField(text, facet, "  - ");
        text.AppendLine();
        AppendList(text, "A good one:", template.Checklist);
        AppendList(text, "Ready to decide when:", template.ReadyToDecide);
        AppendList(text, "Ready to build when:", template.ReadyToBuild);
        if (template.Relations.Count > 0)
        {
            text.AppendLine("Usually connected:");
            foreach (var relation in template.Relations)
            {
                var subject = $"This {template.Name.ToLowerInvariant()}";
                var reading = relation.Direction == "outgoing"
                    ? $"{subject} {RelationPhrases.Phrase(relation.Code)} {relation.With}"
                    : $"{subject} {RelationPhrases.Inverse(relation.Code) ?? $"is the target of {relation.Code}"} {relation.With}";
                text.AppendLine($"- {reading} ({relation.Code}, {relation.Direction}). {relation.Why}");
            }
            text.AppendLine();
        }
    }

    private static void AppendField(StringBuilder text, TemplateField field, string indent)
    {
        var choices = field.Choices is { Count: > 0 } ? $" One of: {string.Join(", ", field.Choices)}." : "";
        var example = field.Example is null || field.Input is TemplateInput.Table or TemplateInput.Group
            ? ""
            : $" e.g. {field.Example.ToJsonString()}";
        text.AppendLine($"{indent}{field.Name}{(field.Required ? "*" : "")}: {field.Label}. {field.Help}{choices}{example}");
        foreach (var column in field.Columns ?? [])
            AppendField(text, column, "  " + indent);
    }

    private static void AppendList(StringBuilder text, string title, IReadOnlyList<string> entries)
    {
        if (entries.Count == 0)
            return;
        text.AppendLine(title);
        foreach (var entry in entries)
            text.AppendLine($"- {entry}");
        text.AppendLine();
    }
}
