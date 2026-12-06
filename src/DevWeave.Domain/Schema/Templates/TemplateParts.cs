using System.Text.Json.Nodes;

namespace DevWeave.Domain.Schema.Templates;

/// <summary>The catalogue's categories, in the order people and agents read them.</summary>
internal static class TemplateCategories
{
    public const string Strategy = "Strategy and scope";
    public const string Decisions = "Decisions";
    public const string BusinessDomain = "Domain";
    public const string Requirements = "Requirements";
    public const string Behaviour = "Behaviour";
    public const string Experience = "Experience";
    public const string Architecture = "Architecture and data";
    public const string Security = "Security and access";
    public const string Quality = "Quality and verification";
    public const string Delivery = "Delivery and operations";

    public static int OrderOf(string category) => category switch
    {
        Strategy => 0,
        Decisions => 1,
        BusinessDomain => 2,
        Requirements => 3,
        Behaviour => 4,
        Experience => 5,
        Architecture => 6,
        Security => 7,
        Quality => 8,
        Delivery => 9,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown template category."),
    };
}

/// <summary>Short forms the template lists are written with.</summary>
internal static class TemplateParts
{
    public static TemplateField F(string name, string label, string help, TemplateInput input, JsonNode? example = null,
        bool required = false, IReadOnlyList<string>? choices = null, IReadOnlyList<TemplateField>? columns = null) =>
        new(name, label, help, input, example, required, choices, columns);

    public static JsonArray A(params string[] values) => new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
}
