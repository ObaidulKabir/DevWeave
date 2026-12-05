using System.Text.Json.Nodes;

namespace DevWeave.Domain.Schema.Templates;

/// <summary>
/// The facts that let any item be weighed against any other, whatever its type: how much it matters, what it is worth,
/// what it costs, how sure its author is, who answers for it and when it is needed. Every template's schema includes
/// them under <c>facets</c>, all optional.
/// </summary>
public static class KnowledgeFacets
{
    public const string PropertyName = "facets";

    public static IReadOnlyList<TemplateField> Fields { get; } =
    [
        new("priority", "Priority", "How much it matters for this release: must, should, could, or won't (not this time).",
            TemplateInput.Choice, "must", Choices: ["must", "should", "could", "won't"]),
        new("value", "Value", "What it is worth to users or the business, compared with other items.",
            TemplateInput.Choice, "high", Choices: ["low", "medium", "high"]),
        new("effort", "Effort", "Rough size of the work it implies, so it can be weighed against value and rolled up.",
            TemplateInput.Choice, "M", Choices: ["XS", "S", "M", "L", "XL"]),
        new("confidence", "Confidence", "How sure the author is. Low confidence is a reason to ask a question or try something small first.",
            TemplateInput.Choice, "medium", Choices: ["low", "medium", "high"]),
        new("owner", "Owner", "The person, role or team who answers for it.", TemplateInput.Text, "Product owner"),
        new("dueBy", "Needed by", "When it is needed, as a date (YYYY-MM-DD).", TemplateInput.Date, "2027-03-31"),
        new("tags", "Tags", "Short labels for filtering.", TemplateInput.List, new JsonArray("checkout", "mvp")),
    ];

    /// <summary>The <c>facets</c> property's JSON Schema, built from <see cref="Fields"/>.</summary>
    public static JsonObject Schema()
    {
        var properties = new JsonObject();
        foreach (var field in Fields)
            properties[field.Name] = KnowledgeTemplateSchema.Annotated(KnowledgeTemplateSchema.Fragment(field), field);
        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["title"] = "Facets",
            ["description"] = "Facts for weighing this item against others. All optional.",
            ["properties"] = properties,
        };
    }
}
