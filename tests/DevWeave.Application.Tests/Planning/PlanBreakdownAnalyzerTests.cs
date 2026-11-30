using DevWeave.Application.Planning;
using DevWeave.Contracts.Planning.V1;

namespace DevWeave.Application.Tests.Planning;

public sealed class PlanBreakdownAnalyzerTests
{
    private const string Description = "Deliver the endpoint and check it with an integration test.";

    [Fact]
    public void A_well_broken_down_plan_reports_its_graph_and_no_warnings()
    {
        // schema -> api -> ui, with docs independent of the api; every item delivers a requirement.
        var plan = Plan(
            knowledge: [Requirement("r1"), Requirement("r2")],
            work:
            [
                Work("schema"),
                Work("api", "schema"),
                Work("ui", "api"),
                Work("docs", "schema"),
            ],
            links: [("schema", "r1"), ("api", "r1"), ("ui", "r2"), ("docs", "r2")]);

        var result = PlanBreakdownAnalyzer.Analyze(plan);

        Assert.Empty(result.Warnings);
        Assert.Equal(4, result.Metrics.WorkItems);
        Assert.Equal(3, result.Metrics.DependencyEdges);
        Assert.Equal(1, result.Metrics.ReadyAtStart);
        Assert.Equal(3, result.Metrics.LongestChain);
        Assert.Equal(2, result.Metrics.MaxParallel);
        Assert.Equal(2, result.Metrics.RequirementsCovered);
        Assert.Equal(new[] { "schema", "api", "ui" }, result.CriticalPath);
        Assert.Equal(0, result.Levels["schema"]);
        Assert.Equal(2, result.Levels["ui"]);
    }

    [Fact]
    public void A_flat_list_with_no_dependencies_is_called_out()
    {
        var plan = Plan(
            knowledge: [Requirement("r1")],
            work: [Work("a"), Work("b"), Work("c")],
            links: [("a", "r1"), ("b", "r1"), ("c", "r1")]);

        var result = PlanBreakdownAnalyzer.Analyze(plan);

        Assert.Contains(result.Warnings, w => w.Code == "flat-plan");
        Assert.Equal(3, result.Metrics.ReadyAtStart);
        Assert.Equal(1, result.Metrics.LongestChain);
    }

    [Fact]
    public void Work_and_requirements_that_are_not_connected_are_listed_by_ref()
    {
        var plan = Plan(
            knowledge: [Requirement("covered"), Requirement("forgotten")],
            work: [Work("a"), Work("b", "a"), Work("orphan", "a")],
            links: [("a", "covered"), ("b", "covered")]);

        var result = PlanBreakdownAnalyzer.Analyze(plan);

        Assert.Equal(new[] { "orphan" }, Warning(result, "work-without-requirement").Refs);
        Assert.Equal(new[] { "forgotten" }, Warning(result, "uncovered-requirement").Refs);
        Assert.Equal(1, result.Metrics.RequirementsCovered);
    }

    [Fact]
    public void Isolated_work_is_flagged_only_when_the_rest_of_the_plan_has_dependencies()
    {
        var withGraph = Plan(
            knowledge: [Requirement("r")],
            work: [Work("a"), Work("b", "a"), Work("loner")],
            links: [("a", "r"), ("b", "r"), ("loner", "r")]);
        Assert.Equal(new[] { "loner" }, Warning(PlanBreakdownAnalyzer.Analyze(withGraph), "isolated-work").Refs);

        var noGraph = Plan(
            knowledge: [Requirement("r")],
            work: [Work("a"), Work("b")],
            links: [("a", "r"), ("b", "r")]);
        Assert.DoesNotContain(PlanBreakdownAnalyzer.Analyze(noGraph).Warnings, w => w.Code == "isolated-work");
    }

    [Fact]
    public void A_plan_that_is_nearly_one_chain_warns_that_agents_would_wait()
    {
        var work = Enumerable.Range(0, 8)
            .Select(i => Work($"step{i}", i == 0 ? null : $"step{i - 1}"))
            .ToArray();
        var plan = Plan(
            knowledge: [Requirement("r")],
            work: work,
            links: work.Select(w => (w.Ref, "r")).ToArray());

        var result = PlanBreakdownAnalyzer.Analyze(plan);

        Assert.Equal(8, result.Metrics.LongestChain);
        Assert.Contains(result.Warnings, w => w.Code == "mostly-sequential");
        Assert.Equal(8, result.CriticalPath.Count);
    }

    [Fact]
    public void Wide_joins_and_thin_descriptions_are_reported()
    {
        var feeders = Enumerable.Range(0, 7).Select(i => Work($"f{i}")).ToList();
        var work = feeders
            .Append(Work("join", feeders.Select(f => f.Ref).ToArray(), description: "TBD"))
            .ToArray();
        var plan = Plan(
            knowledge: [Requirement("r")],
            work: work,
            links: work.Select(w => (w.Ref, "r")).ToArray());

        var result = PlanBreakdownAnalyzer.Analyze(plan);

        Assert.Equal(new[] { "join" }, Warning(result, "wide-join").Refs);
        Assert.Equal(new[] { "join" }, Warning(result, "thin-work-description").Refs);
    }

    [Fact]
    public void A_plan_with_no_work_says_there_is_nothing_to_claim()
    {
        var result = PlanBreakdownAnalyzer.Analyze(Plan([Requirement("r")], [], []));

        Assert.Equal(0, result.Metrics.WorkItems);
        Assert.Equal(0, result.Metrics.LongestChain);
        Assert.Contains(result.Warnings, w => w.Code == "no-work");
        Assert.Empty(result.CriticalPath);
    }

    [Fact]
    public void The_analyzer_stays_safe_on_input_validation_would_refuse()
    {
        // A cycle and a dependency on an unknown ref: validation rejects these, but the analyzer must not hang or throw.
        var plan = Plan(
            knowledge: [Requirement("r")],
            work: [Work("a", "b"), Work("b", "a"), Work("c", "ghost")],
            links: [("a", "r"), ("b", "r"), ("c", "r")]);

        var result = PlanBreakdownAnalyzer.Analyze(plan);

        Assert.Equal(3, result.Metrics.WorkItems);
        Assert.True(result.Levels.ContainsKey("c"));
        Assert.Equal(0, result.Levels["c"]);
    }

    private static PlanBreakdownWarning Warning(PlanBreakdown result, string code) =>
        Assert.Single(result.Warnings, w => w.Code == code);

    private static PlanImportKnowledgeDraftV1 Requirement(string reference) =>
        new(reference, $"FR-{reference}", $"Requirement {reference}", "requirements.functional", "1.0",
            "Internal", "StructuredData", "{}", "Record it");

    private static PlanImportWorkItemDraftV1 Work(string reference, string? dependsOn = null, string description = Description) =>
        new(reference, $"W-{reference}", $"Work {reference}", description, null, "Normal",
            dependsOn is null ? Array.Empty<string>() : new[] { dependsOn });

    private static PlanImportWorkItemDraftV1 Work(string reference, string[] dependsOn, string description = Description) =>
        new(reference, $"W-{reference}", $"Work {reference}", description, null, "Normal", dependsOn);

    private static InitialPlanProposalV1 Plan(
        PlanImportKnowledgeDraftV1[] knowledge,
        PlanImportWorkItemDraftV1[] work,
        (string Work, string Knowledge)[] links) =>
        new("plan", true, knowledge, [], [], [], work,
            links.Select(l => new PlanImportWorkLinkDraftV1(l.Work, l.Knowledge)).ToArray());
}
