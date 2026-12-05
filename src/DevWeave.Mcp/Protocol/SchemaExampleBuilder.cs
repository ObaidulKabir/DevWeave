using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevWeave.Mcp.Protocol;

/// <summary>
/// Exposes a registered JSON Schema document to MCP clients (as parsed JSON) and derives a minimal valid
/// example from it, so an agent can learn the shape a knowledge item's <c>content</c> must have.
/// </summary>
public static class SchemaExampleBuilder
{
    private const int MaxDepth = 6;

    public static JsonElement? ParseSchema(string schemaDocument)
    {
        try
        {
            using var doc = JsonDocument.Parse(schemaDocument);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Returns the example as a JSON-encoded string (the exact form <c>content</c> takes), or null when the schema cannot be read.</summary>
    public static string? BuildExampleContent(string schemaDocument)
    {
        try
        {
            var node = JsonNode.Parse(schemaDocument);
            return Build(node, 0)?.ToJsonString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonNode? Build(JsonNode? schema, int depth)
    {
        if (schema is not JsonObject obj || depth > MaxDepth)
            return null;

        if (obj["const"] is { } constant)
            return constant.DeepClone();
        if (obj["enum"] is JsonArray { Count: > 0 } options)
            return options[0]?.DeepClone();

        var type = obj["type"] switch
        {
            JsonValue v when v.TryGetValue<string>(out var t) => t,
            JsonArray { Count: > 0 } a => a.Select(x => x?.GetValue<string>()).FirstOrDefault(t => t != "null"),
            _ => obj["properties"] is not null ? "object" : null,
        };

        switch (type)
        {
            case "object":
                var result = new JsonObject();
                var required = obj["required"] is JsonArray r
                    ? r.Select(x => x?.GetValue<string>()).Where(x => x is not null).ToHashSet(StringComparer.Ordinal)
                    : new HashSet<string?>();
                if (obj["properties"] is JsonObject props)
                {
                    foreach (var (name, child) in props)
                    {
                        if (required.Contains(name))
                            result[name] = Build(child, depth + 1) ?? JsonValue.Create("string");
                    }
                }
                return result;
            case "array":
                var array = new JsonArray();
                var min = obj["minItems"]?.GetValue<int>() ?? 0;
                if (min > 0 && Build(obj["items"], depth + 1) is { } item)
                {
                    array.Add(item);
                }
                return array;
            case "string":
                return JsonValue.Create("string");
            case "integer":
                return JsonValue.Create(obj["minimum"]?.GetValue<int>() ?? 0);
            case "number":
                return JsonValue.Create(obj["minimum"]?.GetValue<double>() ?? 0d);
            case "boolean":
                return JsonValue.Create(false);
            default:
                return null;
        }
    }
}
