using System.Text.Json.Nodes;

namespace DevWeave.Domain.Schema.Templates;

/// <summary>How a person enters a field. Agents read it as a hint about the value's shape.</summary>
public enum TemplateInput
{
    Text,
    LongText,
    Number,
    Date,
    Choice,
    List,
    Table,
    Group,
    YesNo,
}

/// <summary>
/// One field of a template. For a field the type already had in its earlier schema version, only the label, help and
/// example are added; its validation rules are kept exactly. A new field's rules come from <see cref="Input"/>,
/// <see cref="Choices"/> and <see cref="Columns"/>.
/// </summary>
public sealed record TemplateField(
    string Name,
    string Label,
    string Help,
    TemplateInput Input,
    JsonNode? Example = null,
    bool Required = false,
    IReadOnlyList<string>? Choices = null,
    IReadOnlyList<TemplateField>? Columns = null);

/// <summary>A relation an item of this type usually has. Direction is "outgoing" (this item is the source) or "incoming".</summary>
public sealed record TemplateRelation(string Code, string Direction, string With, string Why);

/// <summary>
/// Everything a person or an agent needs to write a good item of one type, from one source: what the type is for,
/// its fields with help and examples, a quality checklist, the relations it usually has, what makes it ready to decide
/// and ready to build, and a complete example. The JSON Schema that validates content is generated from it.
/// </summary>
public sealed record KnowledgeTemplate(
    string TypeId,
    string Version,
    string Name,
    string Category,
    string KeyPrefix,
    string UseFor,
    string NotFor,
    IReadOnlyList<TemplateField> Fields,
    IReadOnlyList<string> Checklist,
    IReadOnlyList<TemplateRelation> Relations,
    IReadOnlyList<string> ReadyToDecide,
    IReadOnlyList<string> ReadyToBuild,
    string Example);
