using System.Text.Json.Nodes;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema.Templates;

namespace DevWeave.Domain.Tests.Relations;

public sealed class RelationDetailsTests
{
    [Fact]
    public void Details_belong_to_relations_new_designs_use_and_are_explained_and_optional()
    {
        Assert.Equal(12, RelationDetails.Codes.Count);
        foreach (var code in RelationDetails.Codes)
        {
            Assert.True(RelationCatalogue.Find(code) is { Offered: true }, code);
            var fields = RelationDetails.FieldsOf(code);
            Assert.Equal(fields.Count, fields.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count());
            Assert.All(fields, field =>
            {
                Assert.False(field.Required, $"{code}.{field.Name}");
                Assert.False(string.IsNullOrWhiteSpace(field.Label), $"{code}.{field.Name}");
                Assert.False(string.IsNullOrWhiteSpace(field.Help), $"{code}.{field.Name}");
                Assert.NotNull(field.Example);
            });
        }
    }

    [Fact]
    public void Every_example_is_a_value_its_field_accepts()
    {
        foreach (var code in RelationDetails.Codes)
        {
            var properties = JsonNode.Parse(RelationDetails.SchemaOf(code)!)!["properties"]!.AsObject();
            foreach (var field in RelationDetails.FieldsOf(code))
            {
                var schema = properties[field.Name]!;
                if (field.Input == TemplateInput.Choice)
                    Assert.Contains(field.Example!.GetValue<string>(), field.Choices!);
                if (field.Input == TemplateInput.List)
                {
                    Assert.Equal("array", schema["type"]!.GetValue<string>());
                    if (field.Choices is { } choices)
                    {
                        Assert.True(schema["uniqueItems"]!.GetValue<bool>());
                        Assert.All(field.Example!.AsArray(), value => Assert.Contains(value!.GetValue<string>(), choices));
                    }
                }
            }
        }
    }

    [Fact]
    public void A_relation_without_details_has_no_schema()
    {
        Assert.Empty(RelationDetails.FieldsOf("references"));
        Assert.Null(RelationDetails.SchemaOf("references"));
        Assert.Empty(RelationDetails.FieldsOf("registered_by_this_installation"));
    }

    [Fact]
    public void Details_read_as_one_line_in_the_order_the_relation_lists_them()
    {
        Assert.Equal("What for: Takes the card payment; Kind of call: async",
            RelationDetails.Describe("uses", """{"mode":"async","purpose":"Takes the card payment"}"""));
        Assert.Equal("What it does to the data: create, update; Holds the correct value: yes",
            RelationDetails.Describe("writes", """{"sourceOfTruth":true,"operations":["create","update"]}"""));
        Assert.Null(RelationDetails.Describe("uses", null));
    }

    [Fact]
    public void A_proposal_says_why_and_is_decided_once()
    {
        RelationProposal Propose(string rationale) => RelationProposal.Propose(TenantId.New(), ProjectId.New(), KnowledgeItemId.New(),
            KnowledgeItemId.New(), "uses", rationale, null, null, PrincipalId.New());

        Assert.Throws<ArgumentException>(() => Propose("  "));
        var proposal = Propose(" The checkout calls it. ");
        Assert.Equal("The checkout calls it.", proposal.Rationale);

        proposal.Decide(PrincipalId.New(), RelationshipId.New(), " ");
        Assert.Equal(PlanProposalStatus.Accepted, proposal.Status);
        Assert.Null(proposal.DecisionNote);
        Assert.Throws<InvalidOperationException>(() => proposal.Decide(PrincipalId.New(), null, null));
    }
}
