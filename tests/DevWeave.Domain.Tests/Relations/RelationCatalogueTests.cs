using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;

namespace DevWeave.Domain.Tests.Relations;

public sealed class RelationCatalogueTests
{
    private static RelationType Rule(string code)
    {
        var definition = RelationCatalogue.Find(code)!;
        return RelationType.Create(definition.Code, definition.Name, definition.Sources, definition.Targets, definition.Direction, withinFamily: definition.WithinFamily);
    }

    [Fact]
    public void The_catalogue_holds_the_eleven_mandated_relations_and_the_twenty_four_of_the_design_catalogue()
    {
        Assert.Equal(35, RelationCatalogue.All.Count);
        Assert.Equal(35, RelationCatalogue.All.Select(relation => relation.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(RelationTypeCodes.Canonical.Except(RelationCatalogue.All.Select(relation => relation.Code), StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(1, 35), RelationCatalogue.All.Select(relation => relation.Ordinal).Order());
    }

    [Fact]
    public void The_mandated_relations_keep_the_ids_existing_installations_have()
    {
        for (var i = 0; i < RelationTypeCodes.Canonical.Count; i++)
            Assert.Equal(new Guid($"00000000-0000-0000-0000-{i + 1:x12}"), RelationCatalogue.IdOf(RelationCatalogue.Find(RelationTypeCodes.Canonical[i])!).Value);
    }

    [Fact]
    public void Every_relation_is_explained_and_connects_types_that_exist()
    {
        var types = CanonicalKnowledgeCatalogue.Types.Where(type => type.AllowsKnowledgeEnvelope).Select(type => type.TypeId).ToHashSet(StringComparer.Ordinal);
        foreach (var relation in RelationCatalogue.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(relation.Meaning), relation.Code);
            Assert.False(string.IsNullOrWhiteSpace(relation.Group), relation.Code);
            if (relation.Direction == RelationDirection.Bidirectional)
                Assert.Equal(relation.Phrase, relation.Inverse);
            foreach (var typeId in relation.Sources.Concat(relation.Targets))
                Assert.True(types.Contains(typeId) || typeId.StartsWith("plan.", StringComparison.Ordinal) || typeId.StartsWith("design.", StringComparison.Ordinal),
                    $"{relation.Code} names {typeId}, which is neither a type nor an earlier name for one");
        }
    }

    [Theory]
    [InlineData("refines", "requirements.functional", "requirements.nonfunctional", true)]
    [InlineData("refines", "requirements.functional", "strategy.goal", false)]
    [InlineData("contains", "architecture.component", "architecture.component", true)]
    [InlineData("contains", "plan.module", "plan.requirement", true)]
    [InlineData("contains", "strategy.goal", "requirements.functional", false)]
    [InlineData("contains", "note", "note", true)]
    [InlineData("implements", "architecture.component", "architecture.interface", true)]
    [InlineData("implements", "architecture.component", "requirements.functional", false)]
    [InlineData("implements", "plan.module", "plan.requirement", true)]
    [InlineData("satisfies", "architecture.component", "requirements.functional", true)]
    [InlineData("satisfies", "experience.screen", "domain.business-rule", true)]
    [InlineData("verifies", "verification.test-case", "requirements.functional", true)]
    [InlineData("validates", "verification.test-case", "requirements.functional", false)]
    [InlineData("validates", "plan.test-case", "plan.requirement", true)]
    [InlineData("based_on", "architecture.decision", "strategy.assumption", true)]
    [InlineData("runs_on", "architecture.component", "delivery.environment", true)]
    [InlineData("grants", "security.role", "experience.screen", true)]
    [InlineData("grants", "strategy.persona", "experience.screen", false)]
    public void The_rules_say_what_each_relation_may_connect(string code, string source, string target, bool allowed) =>
        Assert.Equal(allowed, Rule(code).Accepts(source, target));

    [Fact]
    public void What_may_connect_two_types_lists_the_specific_relations_first_and_leaves_out_retired_ones()
    {
        var relations = RelationCatalogue.All.Select(relation => Rule(relation.Code)).ToList();

        var between = RelationCatalogue.Between(relations, "verification.test-case", "requirements.functional");

        Assert.Equal(["verifies", "conflicts_with", "depends_on", "derived_from", "references", "supersedes"], between);
    }
}
