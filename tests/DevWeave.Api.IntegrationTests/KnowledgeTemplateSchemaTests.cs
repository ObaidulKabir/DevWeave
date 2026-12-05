using System.Text.Json;
using System.Text.Json.Nodes;
using DevWeave.Domain.Schema;
using DevWeave.Domain.Schema.Templates;
using DevWeave.Mcp.Protocol;
using Json.Schema;

namespace DevWeave.Api.IntegrationTests;

/// <summary>Database-free: every 1.1 schema is a valid JSON Schema that accepts its worked example and everything 1.0 accepted.</summary>
public sealed class KnowledgeTemplateSchemaTests
{
    public static TheoryData<string> TemplatedTypeIds()
    {
        var data = new TheoryData<string>();
        foreach (var template in KnowledgeTemplates.All)
            data.Add(template.TypeId);
        return data;
    }

    [Theory]
    [MemberData(nameof(TemplatedTypeIds))]
    public void The_worked_example_validates_against_the_1_1_schema(string typeId)
    {
        var schema = JsonSchema.FromText(CanonicalKnowledgeCatalogue.TemplateSchemaDocuments[typeId]);
        using var example = JsonDocument.Parse(KnowledgeTemplates.Find(typeId)!.Example);

        var result = schema.Evaluate(example.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });

        Assert.True(result.IsValid, $"{typeId}: {Describe(result)}");
    }

    [Theory]
    [MemberData(nameof(TemplatedTypeIds))]
    public void A_document_valid_under_1_0_is_valid_under_1_1(string typeId)
    {
        var before = CanonicalKnowledgeCatalogue.SchemaDocuments[typeId];
        var document = SchemaExampleBuilder.BuildExampleContent(before)!;
        using var instance = JsonDocument.Parse(document);
        Assert.True(JsonSchema.FromText(before).Evaluate(instance.RootElement).IsValid);

        var result = JsonSchema.FromText(CanonicalKnowledgeCatalogue.TemplateSchemaDocuments[typeId])
            .Evaluate(instance.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });

        Assert.True(result.IsValid, $"{typeId}: {Describe(result)}");
    }

    [Theory]
    [MemberData(nameof(TemplatedTypeIds))]
    public void Facets_outside_their_choices_and_unknown_fields_are_refused(string typeId)
    {
        var schema = JsonSchema.FromText(CanonicalKnowledgeCatalogue.TemplateSchemaDocuments[typeId]);
        var example = JsonNode.Parse(KnowledgeTemplates.Find(typeId)!.Example)!.AsObject();

        var badFacet = example.DeepClone().AsObject();
        badFacet["facets"] = new JsonObject { ["priority"] = "urgent" };
        Assert.False(schema.Evaluate(JsonDocument.Parse(badFacet.ToJsonString()).RootElement).IsValid);

        var unknown = example.DeepClone().AsObject();
        unknown["notAField"] = "x";
        Assert.False(schema.Evaluate(JsonDocument.Parse(unknown.ToJsonString()).RootElement).IsValid);
    }

    private static string Describe(EvaluationResults result)
    {
        var lines = new List<string>();
        void Collect(EvaluationResults node)
        {
            foreach (var error in node.Errors ?? new Dictionary<string, string>())
                lines.Add($"{node.InstanceLocation}: {error.Value}");
            foreach (var detail in node.Details ?? [])
                Collect(detail);
        }
        Collect(result);
        return string.Join("; ", lines);
    }
}
