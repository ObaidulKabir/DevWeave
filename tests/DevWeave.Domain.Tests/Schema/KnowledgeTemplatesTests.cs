using System.Text.Json.Nodes;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using DevWeave.Domain.Schema.Templates;

namespace DevWeave.Domain.Tests.Schema;

public sealed class KnowledgeTemplatesTests
{
    public static TheoryData<string> TemplatedTypeIds()
    {
        var data = new TheoryData<string>();
        foreach (var template in KnowledgeTemplates.All)
            data.Add(template.TypeId);
        return data;
    }

    /// <summary>Types that had a 1.0 schema before templates; their template is version 1.1.</summary>
    public static TheoryData<string> EnrichedTypeIds()
    {
        var data = new TheoryData<string>();
        foreach (var template in KnowledgeTemplates.Enriched)
            data.Add(template.TypeId);
        return data;
    }

    /// <summary>Types that start with a template, at version 1.0.</summary>
    public static TheoryData<string> CoreTypeIds()
    {
        var data = new TheoryData<string>();
        foreach (var template in KnowledgeTemplates.All.Except(KnowledgeTemplates.Enriched))
            data.Add(template.TypeId);
        return data;
    }

    [Fact]
    public void Every_canonical_knowledge_type_has_a_template()
    {
        Assert.Equal(
            CanonicalKnowledgeCatalogue.Types.Where(type => type.AllowsKnowledgeEnvelope).Select(type => type.TypeId).Order(StringComparer.Ordinal),
            KnowledgeTemplates.All.Select(template => template.TypeId).Order(StringComparer.Ordinal));

        Assert.Equal(
            CanonicalKnowledgeCatalogue.SchemaDocuments.Keys.Order(StringComparer.Ordinal),
            KnowledgeTemplates.Enriched.Select(template => template.TypeId).Order(StringComparer.Ordinal));
        Assert.All(KnowledgeTemplates.Enriched, template => Assert.Equal("1.1", template.Version));

        var core = KnowledgeTemplates.All.Except(KnowledgeTemplates.Enriched).ToList();
        Assert.Equal(16, core.Count);
        Assert.All(core, template => Assert.Equal("1.0", template.Version));
    }

    [Fact]
    public void Key_prefixes_tell_the_types_apart_and_templates_are_grouped_by_category()
    {
        Assert.Equal(KnowledgeTemplates.All.Count, KnowledgeTemplates.All.Select(template => template.KeyPrefix).Distinct(StringComparer.Ordinal).Count());

        // Each category appears once, as one run, so pickers and agents read related types together.
        var runs = KnowledgeTemplates.All.Select(template => template.Category).Aggregate(new List<string>(), (seen, category) =>
        {
            if (seen.Count == 0 || seen[^1] != category)
                seen.Add(category);
            return seen;
        });
        Assert.Equal(runs.Distinct(StringComparer.Ordinal), runs);
    }

    [Theory]
    [MemberData(nameof(CoreTypeIds))]
    public void A_core_types_schema_is_its_template_and_its_required_fields_may_not_be_blank(string typeId)
    {
        var template = KnowledgeTemplates.Find(typeId)!;
        var schema = JsonNode.Parse(CanonicalKnowledgeCatalogue.TemplateSchemaDocuments[typeId])!.AsObject();

        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(
            template.Fields.Where(field => field.Required).Select(field => field.Name),
            schema["required"]!.AsArray().Select(node => node!.GetValue<string>()));
        Assert.NotEmpty(schema["required"]!.AsArray());

        var properties = schema["properties"]!.AsObject();
        Assert.Equal(
            template.Fields.Select(field => field.Name).Append(KnowledgeFacets.PropertyName),
            properties.Select(property => property.Key));
        Assert.All(template.Fields, field => AssertNotBlank($"{typeId}.{field.Name}", field, properties[field.Name]!.AsObject()));
        Assert.All(template.Fields, field => AssertDescribed(typeId, field));
    }

    private static void AssertNotBlank(string path, TemplateField field, JsonObject schema)
    {
        if (field.Required && field.Input is TemplateInput.Text or TemplateInput.LongText)
            Assert.True(schema["minLength"]?.GetValue<int>() == 1, $"{path} may be empty text");
        if (field.Required && field.Input is TemplateInput.List or TemplateInput.Table)
            Assert.True(schema["minItems"]?.GetValue<int>() == 1, $"{path} may be an empty list");
        var columns = (field.Input == TemplateInput.Table ? schema["items"] : schema)!["properties"] as JsonObject;
        foreach (var column in field.Columns ?? [])
            AssertNotBlank($"{path}.{column.Name}", column, columns![column.Name]!.AsObject());
    }

    [Theory]
    [MemberData(nameof(EnrichedTypeIds))]
    public void Version_1_1_keeps_every_1_0_field_with_exactly_the_same_rules(string typeId)
    {
        var before = JsonNode.Parse(CanonicalKnowledgeCatalogue.SchemaDocuments[typeId])!.AsObject();
        var after = JsonNode.Parse(CanonicalKnowledgeCatalogue.TemplateSchemaDocuments[typeId])!.AsObject();

        Assert.True(JsonNode.DeepEquals(before["required"], after["required"]), $"{typeId}: required fields changed");
        Assert.False(after["additionalProperties"]!.GetValue<bool>());

        var beforeProperties = before["properties"]!.AsObject();
        var afterProperties = after["properties"]!.AsObject();
        foreach (var (name, rules) in beforeProperties)
        {
            Assert.True(afterProperties.ContainsKey(name), $"{typeId}.{name} is missing from 1.1");
            Assert.True(
                JsonNode.DeepEquals(KnowledgeTemplateSchema.RulesOnly(rules), KnowledgeTemplateSchema.RulesOnly(afterProperties[name])),
                $"{typeId}.{name} validates differently in 1.1");
        }
        Assert.True(afterProperties.ContainsKey(KnowledgeFacets.PropertyName), $"{typeId} has no facets");
    }

    [Theory]
    [MemberData(nameof(EnrichedTypeIds))]
    public void Every_field_is_described_and_only_the_1_0_required_fields_are_required(string typeId)
    {
        var template = KnowledgeTemplates.Find(typeId)!;
        var before = JsonNode.Parse(CanonicalKnowledgeCatalogue.SchemaDocuments[typeId])!.AsObject();
        var required = before["required"]!.AsArray().Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var existing = before["properties"]!.AsObject().Select(property => property.Key).ToHashSet(StringComparer.Ordinal);

        Assert.Subset(template.Fields.Select(field => field.Name).ToHashSet(StringComparer.Ordinal), existing);
        foreach (var field in template.Fields)
        {
            Assert.Equal(required.Contains(field.Name), field.Required);
            AssertDescribed(typeId, field);
        }
        Assert.Equal(template.Fields.Count, template.Fields.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(TemplatedTypeIds))]
    public void Every_template_says_what_it_is_for_how_to_check_it_and_when_it_is_ready(string typeId)
    {
        var template = KnowledgeTemplates.Find(typeId)!;

        Assert.False(string.IsNullOrWhiteSpace(template.Name));
        Assert.False(string.IsNullOrWhiteSpace(template.Category));
        Assert.Matches("^[A-Z]{2,5}$", template.KeyPrefix);
        Assert.False(string.IsNullOrWhiteSpace(template.UseFor));
        Assert.False(string.IsNullOrWhiteSpace(template.NotFor));
        Assert.NotEmpty(template.Checklist);
        Assert.NotEmpty(template.ReadyToDecide);
        Assert.NotEmpty(template.ReadyToBuild);
        Assert.IsType<JsonObject>(JsonNode.Parse(template.Example));
    }

    [Theory]
    [MemberData(nameof(TemplatedTypeIds))]
    public void Every_relation_a_template_suggests_is_one_the_rules_allow(string typeId)
    {
        var typeByName = KnowledgeTemplates.All.ToDictionary(template => template.Name.ToLowerInvariant(), template => template.TypeId, StringComparer.Ordinal);
        var relations = KnowledgeTemplates.Find(typeId)!.Relations;
        Assert.NotEmpty(relations);
        Assert.Equal(relations.Count, relations.Select(relation => (relation.Code, relation.Direction)).Distinct().Count());

        foreach (var relation in relations)
        {
            var definition = RelationCatalogue.Find(relation.Code);
            Assert.True(definition is { Offered: true }, $"{typeId} suggests {relation.Code}, which is not offered for new designs");
            Assert.Contains(relation.Direction, new[] { "outgoing", "incoming" });

            var rule = RelationType.Create(definition.Code, definition.Name, definition.Sources, definition.Targets, withinFamily: definition.WithinFamily);
            var others = relation.With == "any item" ? KnowledgeTemplates.All.Select(template => template.TypeId) : relation.With.Split(", ").Select(name =>
                typeByName.TryGetValue(name, out var other) ? other : throw new Xunit.Sdk.XunitException($"{typeId} suggests a relation with '{name}', which is no type's name"));
            foreach (var other in others)
            {
                var (source, target) = relation.Direction == "outgoing" ? (typeId, other) : (other, typeId);
                Assert.True(rule.Accepts(source, target), $"{typeId} suggests {relation.Code} from {source} to {target}, which the rules refuse");
            }
        }
    }

    [Fact]
    public void Facets_are_optional_and_described()
    {
        var schema = KnowledgeFacets.Schema();
        Assert.Null(schema["required"]);
        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.All(KnowledgeFacets.Fields, field => AssertDescribed("facets", field));
    }

    [Fact]
    public void Version_1_0_ids_are_unchanged_and_1_1_is_published_beside_them()
    {
        foreach (var typeId in CanonicalKnowledgeCatalogue.SchemaDocuments.Keys)
        {
            Assert.Equal(CanonicalKnowledgeCatalogue.StableSchemaId(typeId), CanonicalKnowledgeCatalogue.StableSchemaId(typeId, "1.0"));
            Assert.NotEqual(CanonicalKnowledgeCatalogue.StableSchemaId(typeId, "1.0"), CanonicalKnowledgeCatalogue.StableSchemaId(typeId, "1.1"));
        }

        var published = CanonicalKnowledgeCatalogue.PublishedSchemas().ToList();
        var core = KnowledgeTemplates.All.Count - KnowledgeTemplates.Enriched.Count;
        Assert.Equal(CanonicalKnowledgeCatalogue.SchemaDocuments.Count * 2 + core, published.Count);
        Assert.Equal(published.Count, published.Select(schema => schema.Id).Distinct().Count());
        Assert.Equal(published.Count, published.Select(schema => (schema.Namespace, schema.Version)).Distinct().Count());
        Assert.All(published, schema => Assert.True(schema.IsActive));
    }

    [Theory]
    [InlineData("1.1", "1.0", 1)]
    [InlineData("1.10", "1.9", 1)]
    [InlineData("1.0", "1.0", 0)]
    [InlineData("2.0", "10.0", -1)]
    public void Schema_versions_compare_part_by_part(string left, string right, int expected)
    {
        Assert.Equal(expected, Math.Sign(CanonicalKnowledgeCatalogue.CompareVersions(left, right)));
    }

    private static void AssertDescribed(string typeId, TemplateField field)
    {
        Assert.False(string.IsNullOrWhiteSpace(field.Label), $"{typeId}.{field.Name} has no label");
        Assert.False(string.IsNullOrWhiteSpace(field.Help), $"{typeId}.{field.Name} has no help");
        if (field.Input == TemplateInput.Choice)
            Assert.NotEmpty(field.Choices ?? []);
        if (field.Input is TemplateInput.Table or TemplateInput.Group)
        {
            Assert.NotEmpty(field.Columns ?? []);
            foreach (var column in field.Columns!)
                AssertDescribed($"{typeId}.{field.Name}", column);
        }
    }
}
