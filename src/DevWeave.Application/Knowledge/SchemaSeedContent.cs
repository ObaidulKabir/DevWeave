using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevWeave.Application.Knowledge;

/// <summary>
/// Builds the smallest document that satisfies a JSON Schema's required fields, filling text fields from a given
/// piece of prose. It is used to give a draft Knowledge item something to review, for example the rationale of an
/// expansion proposal, instead of an empty shell. The result is a starting point for a person to edit, never
/// approved content; callers should still validate it against the schema and fall back to no content when the
/// schema uses shapes this does not understand (it returns null for those rather than guessing).
/// </summary>
public static class SchemaSeedContent
{
    private const int MaxDepth = 6;

    public static string? TryBuild(string schemaJson, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        try
        {
            using var document = JsonDocument.Parse(schemaJson);
            return Build(document.RootElement, name: string.Empty, text.Trim(), depth: 0)?.ToJsonString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonNode? Build(JsonElement schema, string name, string text, int depth)
    {
        if (depth > MaxDepth || schema.ValueKind != JsonValueKind.Object)
            return null;

        // Compositions and references need real schema resolution; do not guess at them.
        if (schema.TryGetProperty("oneOf", out _) || schema.TryGetProperty("anyOf", out _) ||
            schema.TryGetProperty("allOf", out _) || schema.TryGetProperty("$ref", out _))
            return null;

        if (schema.TryGetProperty("const", out var constant))
            return JsonNode.Parse(constant.GetRawText());

        if (schema.TryGetProperty("enum", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            return JsonNode.Parse(choices[0].GetRawText());

        return TypeOf(schema) switch
        {
            "string" => BuildString(schema, name, text),
            "integer" => JsonValue.Create(MinimumOf(schema)),
            "number" => JsonValue.Create(MinimumOf(schema)),
            "boolean" => JsonValue.Create(false),
            "array" => BuildArray(schema, name, text, depth),
            "object" => BuildObject(schema, text, depth),
            _ => null,
        };
    }

    private static JsonNode? BuildString(JsonElement schema, string name, string text)
    {
        var format = schema.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        var value = format switch
        {
            "date-time" => DateTimeOffset.UtcNow.ToString("O"),
            "date" => DateTimeOffset.UtcNow.ToString("yyyy-MM-dd"),
            "uuid" => Guid.NewGuid().ToString(),
            _ => string.Equals(name, "id", StringComparison.OrdinalIgnoreCase) ? "DRAFT-1" : text,
        };

        if (schema.TryGetProperty("maxLength", out var max) && max.TryGetInt32(out var maxLength) && maxLength > 0 && value.Length > maxLength)
            value = value[..maxLength];
        if (schema.TryGetProperty("minLength", out var min) && min.TryGetInt32(out var minLength) && value.Length < minLength)
            value = value.PadRight(minLength, '.');
        return JsonValue.Create(value);
    }

    private static JsonNode? BuildArray(JsonElement schema, string name, string text, int depth)
    {
        var count = schema.TryGetProperty("minItems", out var min) && min.TryGetInt32(out var n) ? Math.Max(n, 0) : 0;
        var array = new JsonArray();
        if (count == 0)
            return array;

        if (!schema.TryGetProperty("items", out var items))
            return null;

        for (var i = 0; i < count; i++)
        {
            var element = Build(items, name, text, depth + 1);
            if (element is null)
                return null;
            array.Add(element);
        }

        return array;
    }

    private static JsonNode? BuildObject(JsonElement schema, string text, int depth)
    {
        var result = new JsonObject();
        if (!schema.TryGetProperty("required", out var required) || required.ValueKind != JsonValueKind.Array)
            return result;

        var properties = schema.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
        foreach (var requiredName in required.EnumerateArray().Select(r => r.GetString()).OfType<string>())
        {
            if (properties.ValueKind != JsonValueKind.Object || !properties.TryGetProperty(requiredName, out var child))
                return null;

            var value = Build(child, requiredName, text, depth + 1);
            if (value is null)
                return null;
            result[requiredName] = value;
        }

        return result;
    }

    private static string? TypeOf(JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out var type))
            return null;
        if (type.ValueKind == JsonValueKind.String)
            return type.GetString();
        if (type.ValueKind == JsonValueKind.Array)
            return type.EnumerateArray().Select(t => t.GetString()).FirstOrDefault(t => t is not null and not "null");
        return null;
    }

    private static long MinimumOf(JsonElement schema) =>
        schema.TryGetProperty("minimum", out var m) && m.TryGetInt64(out var value) ? value : 0;
}
