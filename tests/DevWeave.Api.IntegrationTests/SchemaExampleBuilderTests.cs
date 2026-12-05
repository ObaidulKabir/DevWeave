using System.Text.Json;
using DevWeave.Domain.Schema;
using DevWeave.Mcp.Protocol;
using Json.Schema;

namespace DevWeave.Api.IntegrationTests;

/// <summary>Database-free: the example content list_schemas offers must satisfy the schema it was derived from.</summary>
public sealed class SchemaExampleBuilderTests
{
    public static TheoryData<string> CanonicalTypeIds()
    {
        var data = new TheoryData<string>();
        foreach (var typeId in CanonicalKnowledgeCatalogue.SchemaDocuments.Keys)
            data.Add(typeId);
        return data;
    }

    [Theory]
    [MemberData(nameof(CanonicalTypeIds))]
    public void Example_content_validates_against_its_canonical_schema(string typeId)
    {
        var document = CanonicalKnowledgeCatalogue.SchemaDocuments[typeId];

        var example = SchemaExampleBuilder.BuildExampleContent(document);

        Assert.False(string.IsNullOrWhiteSpace(example));
        using var instance = JsonDocument.Parse(example!);
        var result = JsonSchema.FromText(document).Evaluate(instance.RootElement);
        Assert.True(result.IsValid, $"{typeId}: {example}");
        Assert.NotNull(SchemaExampleBuilder.ParseSchema(document));
    }

    [Fact]
    public void Unreadable_schema_yields_no_example()
    {
        Assert.Null(SchemaExampleBuilder.BuildExampleContent("not json"));
        Assert.Null(SchemaExampleBuilder.ParseSchema("not json"));
    }
}
