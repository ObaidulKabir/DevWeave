using System.Text.Json.Nodes;

namespace DevWeave.Domain.Schema.Templates;

/// <summary>
/// Builds a template's JSON Schema from the type's earlier schema document. Fields the type already had keep their
/// rules exactly and gain only a title, description and example (standard JSON Schema annotations, which do not affect
/// validation). New fields and the shared facets are added as optional properties. So every document the earlier
/// version accepted, the new version accepts too. A type that starts with a template has no earlier document: its whole
/// schema comes from the template.
/// </summary>
public static class KnowledgeTemplateSchema
{
    private static readonly string[] Annotations = ["title", "description", "examples"];

    /// <summary>
    /// The schema of a type that starts with this template. Unlike a field added to an existing type, a required field
    /// here may not be blank: text needs a character, a list or table needs a row.
    /// </summary>
    public static string Build(KnowledgeTemplate template)
    {
        var properties = new JsonObject();
        foreach (var field in template.Fields)
            properties[field.Name] = Annotated(NotBlank(Fragment(field), field), field);
        properties[KnowledgeFacets.PropertyName] = KnowledgeFacets.Schema();

        return new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["title"] = template.Name,
            ["description"] = template.UseFor,
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray(template.Fields.Where(f => f.Required).Select(f => (JsonNode)JsonValue.Create(f.Name)!).ToArray()),
            ["properties"] = properties,
        }.ToJsonString();
    }

    private static JsonObject NotBlank(JsonObject schema, TemplateField field)
    {
        if (field.Required && field.Input is TemplateInput.Text or TemplateInput.LongText)
            schema["minLength"] = 1;
        if (field.Required && field.Input is TemplateInput.List or TemplateInput.Table)
            schema["minItems"] = 1;

        var columns = (field.Input == TemplateInput.Table ? schema["items"] : schema)?["properties"] as JsonObject;
        foreach (var column in field.Columns ?? [])
            NotBlank(columns![column.Name]!.AsObject(), column);
        return schema;
    }

    public static string Build(string baseDocument, KnowledgeTemplate template)
    {
        var root = JsonNode.Parse(baseDocument)!.AsObject();
        root["title"] = template.Name;
        root["description"] = template.UseFor;
        var properties = root["properties"]!.AsObject();
        foreach (var field in template.Fields)
        {
            if (properties[field.Name] is JsonObject existing)
                Annotated(existing, field);
            else
                properties[field.Name] = Annotated(Fragment(field), field);
        }
        properties[KnowledgeFacets.PropertyName] = KnowledgeFacets.Schema();
        return root.ToJsonString();
    }

    /// <summary>The validation rules for a new field, from how it is entered.</summary>
    public static JsonObject Fragment(TemplateField field) => field.Input switch
    {
        TemplateInput.Number => new JsonObject { ["type"] = "number" },
        TemplateInput.YesNo => new JsonObject { ["type"] = "boolean" },
        TemplateInput.Date => new JsonObject { ["type"] = "string", ["format"] = "date" },
        TemplateInput.Choice => new JsonObject
        {
            ["type"] = "string",
            ["enum"] = Values(field.Choices ?? []),
        },
        // A list with choices is a set: each choice at most once.
        TemplateInput.List when field.Choices is { } choices => new JsonObject
        {
            ["type"] = "array",
            ["uniqueItems"] = true,
            ["items"] = new JsonObject { ["type"] = "string", ["enum"] = Values(choices) },
        },
        TemplateInput.List => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
        TemplateInput.Table => new JsonObject
        {
            ["type"] = "array",
            ["items"] = ObjectOf(field.Columns ?? []),
        },
        TemplateInput.Group => ObjectOf(field.Columns ?? []),
        _ => new JsonObject { ["type"] = "string" },
    };

    public static JsonObject Annotated(JsonObject schema, TemplateField field)
    {
        schema["title"] = field.Label;
        schema["description"] = field.Help;
        if (field.Example is not null)
            schema["examples"] = new JsonArray(field.Example.DeepClone());
        return schema;
    }

    /// <summary>A copy of a property's schema without annotations, to compare the rules two versions apply.</summary>
    public static JsonNode? RulesOnly(JsonNode? schema)
    {
        if (schema is not JsonObject obj)
            return schema?.DeepClone();
        var copy = new JsonObject();
        foreach (var (name, value) in obj)
        {
            if (Annotations.Contains(name))
                continue;
            copy[name] = name == "properties" && value is JsonObject nested
                ? new JsonObject(nested.Select(p => KeyValuePair.Create(p.Key, RulesOnly(p.Value))))
                : RulesOnly(value);
        }
        return copy;
    }

    private static JsonArray Values(IReadOnlyList<string> values) =>
        new(values.Select(value => (JsonNode)JsonValue.Create(value)!).ToArray());

    /// <summary>The rules for an object that holds exactly these fields.</summary>
    public static JsonObject ObjectOf(IReadOnlyList<TemplateField> columns)
    {
        var properties = new JsonObject();
        foreach (var column in columns)
            properties[column.Name] = Annotated(Fragment(column), column);
        var schema = new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = properties };
        var required = columns.Where(c => c.Required).Select(c => (JsonNode)JsonValue.Create(c.Name)!).ToArray();
        if (required.Length > 0)
            schema["required"] = new JsonArray(required);
        return schema;
    }
}
