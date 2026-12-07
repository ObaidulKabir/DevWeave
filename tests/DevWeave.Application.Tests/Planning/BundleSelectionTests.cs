using DevWeave.Application.Planning;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Tests.Planning;

/// <summary>What an agent is given to build an item, on a small cake shop: an order service that takes orders and payments.</summary>
public sealed class BundleSelectionTests
{
    private readonly TenantId _tenant = TenantId.New();
    private readonly ProjectId _project = ProjectId.New();
    private readonly Dictionary<string, KnowledgeItem> _items = [];
    private readonly List<Relationship> _edges = [];

    public BundleSelectionTests()
    {
        Add("REQ-1", "requirements.functional");
        Add("REQ-2", "requirements.functional");
        Add("CMP-1", "architecture.component");
        Add("CMP-2", "architecture.component");
        Add("SCR-1", "experience.screen");
        Add("INT-1", "architecture.interface");
        Add("INT-2", "architecture.interface");
        Add("ENT-1", "domain.entity");
        Add("DS-1", "architecture.data-store");
        Add("SM-1", "behaviour.state-machine");
        Add("RULE-1", "domain.business-rule");
        Add("NFR-1", "requirements.nonfunctional");
        Add("ADR-1", "architecture.decision");
        Add("ROLE-1", "security.role");
        Add("NODE-1", "architecture.node");
        Add("TC-1", "verification.test-case");
        Add("TC-2", "verification.test-case");
        Add("GOAL-1", "strategy.goal");
        Add("PER-1", "strategy.persona");
        Add("OQ-1", "governance.open-question");

        Connect("CMP-1", "satisfies", "REQ-1");
        Connect("CMP-1", "satisfies", "REQ-2");
        Connect("SCR-1", "satisfies", "REQ-1");
        Connect("ADR-1", "satisfies", "REQ-1");
        Connect("CMP-1", "exposes", "INT-1");
        Connect("CMP-1", "uses", "CMP-2");
        Connect("CMP-2", "exposes", "INT-2");
        Connect("CMP-2", "satisfies", "REQ-2");
        Connect("CMP-1", "writes", "ENT-1", """{"operations":["create"]}""");
        Connect("DS-1", "stores", "ENT-1");
        Connect("SM-1", "depends_on", "ENT-1");
        Connect("RULE-1", "governs", "ENT-1");
        Connect("NFR-1", "governs", "CMP-1");
        Connect("ROLE-1", "grants", "SCR-1");
        Connect("CMP-1", "runs_on", "NODE-1");
        Connect("TC-1", "verifies", "REQ-1");
        Connect("TC-2", "verifies", "REQ-2");
        Connect("REQ-1", "contributes_to", "GOAL-1");
        Connect("REQ-1", "serves", "PER-1");
        Connect("REQ-1", "depends_on", "OQ-1");
    }

    [Fact]
    public void A_requirement_brings_the_parts_that_satisfy_it_and_everything_building_them_needs()
    {
        var bundle = Select("REQ-1");

        Assert.Equal(["REQ-1"], Keys(bundle, BundleSection.Build));
        Assert.Equal(["OQ-1"], Keys(bundle, BundleSection.OpenPoints));
        Assert.Equal(["TC-1"], Keys(bundle, BundleSection.Checks));
        Assert.Equal(["CMP-1", "CMP-2", "SCR-1"], Keys(bundle, BundleSection.Parts));
        Assert.Equal(["ADR-1", "NFR-1", "RULE-1"], Keys(bundle, BundleSection.Rules));
        Assert.Equal(["INT-1", "INT-2"], Keys(bundle, BundleSection.Contracts));
        Assert.Equal(["DS-1", "ENT-1"], Keys(bundle, BundleSection.Data));
        Assert.Equal(["SM-1"], Keys(bundle, BundleSection.Behaviour));
        Assert.Equal(["ROLE-1"], Keys(bundle, BundleSection.Access));
        Assert.Equal(["NODE-1"], Keys(bundle, BundleSection.Operation));
        Assert.Equal(["GOAL-1", "PER-1"], Keys(bundle, BundleSection.Purpose));
        Assert.All(bundle.Where(entry => entry.Section == BundleSection.Purpose), entry => Assert.True(entry.Mention));

        // The same service satisfies another requirement. That is other work.
        Assert.DoesNotContain(bundle, entry => entry.Item.Key is "REQ-2" or "TC-2");
        var connection = Assert.Single(Assert.Single(bundle, entry => entry.Item.Key == "ENT-1").Connections);
        Assert.Equal("CMP-1 title writes ENT-1 title", connection.Reads);
        Assert.Equal("What it does to the data: create", connection.Details);
    }

    [Fact]
    public void A_component_brings_the_requirements_it_satisfies_and_their_tests()
    {
        var bundle = Select("CMP-1");

        Assert.Equal(["REQ-1", "REQ-2"], Keys(bundle, BundleSection.Requirements));
        Assert.Equal(["TC-1", "TC-2"], Keys(bundle, BundleSection.Checks));
        Assert.Equal(["NFR-1", "RULE-1"], Keys(bundle, BundleSection.Rules));
        Assert.Equal(["INT-1", "INT-2"], Keys(bundle, BundleSection.Contracts));
        // The screen satisfies the same requirement, but building the service is not building the screen.
        Assert.DoesNotContain(bundle, entry => entry.Item.Key == "SCR-1");
    }

    [Fact]
    public void An_interface_brings_what_offers_it_but_not_what_else_that_does()
    {
        Connect("CMP-2", "uses", "INT-1");

        var bundle = Select("INT-1");

        Assert.False(Assert.Single(bundle, entry => entry.Item.Key == "CMP-1").Mention);
        Assert.True(Assert.Single(bundle, entry => entry.Item.Key == "CMP-2").Mention);
        Assert.Equal(["NFR-1"], Keys(bundle, BundleSection.Rules));
        Assert.DoesNotContain(bundle, entry => entry.Item.Key is "ENT-1" or "REQ-1");
    }

    [Fact]
    public void What_was_removed_rejected_or_is_not_readable_is_not_followed()
    {
        _items["NFR-1"].Reject();
        _edges.Single(edge => edge.SourceItemId == _items["SCR-1"].Id).Revoke();
        var readable = _items.Values.Where(item => item.Key != "ENT-1").ToDictionary(item => item.Id);

        var bundle = BundleSelection.Select([_items["REQ-1"]], readable, _edges);

        Assert.DoesNotContain(bundle, entry => entry.Item.Key is "NFR-1" or "SCR-1" or "ROLE-1" or "ENT-1" or "DS-1");
        Assert.Contains(bundle, entry => entry.Item.Key == "CMP-1");
    }

    [Fact]
    public void An_item_that_is_only_named_at_first_is_given_in_full_when_something_else_needs_it()
    {
        // The requirement mentions the entity, and the service that satisfies it writes it.
        Connect("REQ-1", "references", "ENT-1");

        var order = Assert.Single(Select("REQ-1"), entry => entry.Item.Key == "ENT-1");

        Assert.False(order.Mention);
        Assert.Equal(BundleSection.Data, order.Section);
        Assert.Equal(2, order.Connections.Count);
        Assert.Contains(Select("REQ-1"), entry => entry.Item.Key == "DS-1");
    }

    [Fact]
    public void A_flow_that_satisfies_it_brings_the_components_that_take_part()
    {
        Add("REQ-3", "requirements.functional");
        Add("FLOW-1", "behaviour.flow");
        Connect("FLOW-1", "satisfies", "REQ-3");
        Connect("CMP-1", "participates_in", "FLOW-1");
        Connect("PER-1", "participates_in", "FLOW-1");

        var bundle = Select("REQ-3");

        Assert.Contains(bundle, entry => entry.Item.Key == "CMP-1" && !entry.Mention);
        Assert.Contains(bundle, entry => entry.Item.Key == "ENT-1");
        Assert.True(Assert.Single(bundle, entry => entry.Item.Key == "PER-1").Mention);
    }

    [Fact]
    public void A_rule_a_part_has_to_satisfy_holds_for_any_change_to_it()
    {
        Add("NFR-2", "requirements.nonfunctional");
        Connect("CMP-1", "satisfies", "NFR-2");

        Assert.Contains("NFR-2", Keys(Select("REQ-1"), BundleSection.Rules));
    }

    [Fact]
    public void A_relation_an_installation_added_itself_is_taken_seriously()
    {
        Add("K-04", "design.decision");
        Connect("K-04", "supports", "REQ-1");

        Assert.False(Assert.Single(Select("REQ-1"), entry => entry.Item.Key == "K-04").Mention);
    }

    /// <summary>An earlier project: hardly any relations, and everything said by where it sits in the outline.</summary>
    [Fact]
    public void The_outline_says_where_an_item_belongs_when_no_relation_does()
    {
        _items.Clear();
        _edges.Clear();
        Add("K-01", "plan.goal");
        Add("K-ORD", "plan.module");
        Add("K-AUTH", "plan.module");
        Add("K-02", "plan.requirement");
        Add("K-03", "plan.requirement");
        Add("K-04", "design.decision");
        Add("K-05", "plan.constraint");
        Add("K-07", "design.decision");
        var parents = new Dictionary<KnowledgeItemId, KnowledgeItemId?>
        {
            [_items["K-01"].Id] = null,
            [_items["K-ORD"].Id] = _items["K-01"].Id,
            [_items["K-AUTH"].Id] = _items["K-01"].Id,
            [_items["K-02"].Id] = _items["K-ORD"].Id,
            [_items["K-03"].Id] = _items["K-ORD"].Id,
            [_items["K-04"].Id] = _items["K-ORD"].Id,
            [_items["K-05"].Id] = _items["K-ORD"].Id,
            [_items["K-07"].Id] = _items["K-AUTH"].Id,
        };

        var requirement = BundleSelection.Select([_items["K-02"]], All, _edges, parents);
        Assert.Equal(["K-ORD"], Keys(requirement, BundleSection.Parts));
        Assert.Equal(["K-04", "K-05"], Keys(requirement, BundleSection.Rules));
        Assert.Equal("In the plan, K-02 title is part of K-ORD title",
            Assert.Single(Assert.Single(requirement, entry => entry.Item.Key == "K-ORD").Connections).Reads);
        Assert.True(Assert.Single(requirement, entry => entry.Item.Key == "K-01").Mention);
        // The requirement beside it, and what another module decided, are other work.
        Assert.DoesNotContain(requirement, entry => entry.Item.Key is "K-03" or "K-07" or "K-AUTH");

        // What a relation says about a neighbour counts for more than where it sits.
        Connect("K-05", "conflicts_with", "K-02");
        var contested = BundleSelection.Select([_items["K-02"]], All, _edges, parents);
        Assert.Equal(["K-05"], Keys(contested, BundleSection.OpenPoints));
        Assert.Equal(["K-04"], Keys(contested, BundleSection.Rules));

        var module = BundleSelection.Select([_items["K-ORD"]], All, _edges, parents);
        Assert.Equal(["K-02", "K-03"], Keys(module, BundleSection.Requirements));
        Assert.Equal(["K-04", "K-05"], Keys(module, BundleSection.Rules));
        // Beside a module under the root sits the rest of the plan.
        Assert.DoesNotContain(module, entry => entry.Item.Key == "K-AUTH");
    }

    [Fact]
    public void What_the_work_names_comes_with_it()
    {
        Add("ADR-9", "architecture.decision");

        var named = Assert.Single(BundleSelection.Select([_items["REQ-1"]], All, _edges, named: [_items["ADR-9"]]), entry => entry.Item.Key == "ADR-9");

        Assert.Equal("The work names ADR-9", Assert.Single(named.Connections).Reads);
    }

    [Fact]
    public void Work_on_several_items_holds_each_item_once()
    {
        var bundle = BundleSelection.Select([_items["REQ-1"], _items["REQ-2"], _items["REQ-1"]], All, _edges);

        Assert.Equal(["REQ-1", "REQ-2"], Keys(bundle, BundleSection.Build));
        Assert.Equal(bundle.Count, bundle.Select(entry => entry.Item.Id).Distinct().Count());
        Assert.Equal(["TC-1", "TC-2"], Keys(bundle, BundleSection.Checks));
    }

    [Fact]
    public void The_order_of_an_answer_is_the_order_an_agent_needs_it_in()
    {
        var sections = Select("REQ-1").Select(entry => entry.Section).ToArray();

        Assert.Equal(sections.Order(), sections);
        Assert.Equal(BundleSection.Build, sections[0]);
    }

    private Dictionary<KnowledgeItemId, KnowledgeItem> All => _items.Values.ToDictionary(item => item.Id);

    private IReadOnlyList<SelectedItem> Select(string key) => BundleSelection.Select([_items[key]], All, _edges);

    private static string[] Keys(IEnumerable<SelectedItem> bundle, BundleSection section) =>
        bundle.Where(entry => entry.Section == section).Select(entry => entry.Item.Key).Order(StringComparer.Ordinal).ToArray();

    private void Add(string key, string typeId) => _items.Add(key, KnowledgeItem.Create(
        _tenant, _project, key, $"{key} title", Classification.Internal, RepresentationKind.StructuredData, typeId, "1.0", PrincipalId.New()));

    private void Connect(string source, string code, string target, string? details = null) => _edges.Add(Relationship.Create(
        _tenant, _project, _items[source].Id, _items[target].Id, code, PrincipalId.New(), details: details));
}
