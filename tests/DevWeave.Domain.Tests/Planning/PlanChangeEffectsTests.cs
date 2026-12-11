using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Domain.Tests.Planning;

/// <summary>What a new plan version does to running work (rule 4 of docs/control-plane-rules.md).</summary>
public sealed class PlanChangeEffectsTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly ProjectId Project = ProjectId.New();
    private static readonly Guid[] Nothing = [];

    private readonly Guid _changed = Guid.NewGuid();
    private readonly Guid _gone = Guid.NewGuid();
    private readonly Guid _added = Guid.NewGuid();
    private readonly Guid _dependsOnChanged = Guid.NewGuid();
    private readonly Guid _dependsFurther = Guid.NewGuid();
    private readonly Guid _changedDependsOnIt = Guid.NewGuid();
    private readonly Guid _dependsOnAdded = Guid.NewGuid();
    private readonly Guid _apart = Guid.NewGuid();
    private readonly Dictionary<WorkPackage, Guid[]> _builds = [];

    private WorkPackage Work(string key, params Guid[] items)
    {
        var work = WorkPackage.Create(Tenant, Project, CampaignId.New(), Guid.NewGuid(), key, key, scopeWorkItemIds: [Guid.NewGuid()]);
        _builds[work] = items;
        return work;
    }

    private Dictionary<string, (WorkEffect, WorkEffectCause)> Effects(PlanVersionKind kind, PlanItemChanges changes, params WorkItemDependency[] waits) =>
        PlanChangeEffects.Of(kind, [.. _builds.Keys], work => _builds[work], changes,
            [
                (_dependsOnChanged, _changed, RelationTypeCodes.DependsOn, true),
                (_dependsFurther, _dependsOnChanged, RelationTypeCodes.Implements, true),
                (_changed, _changedDependsOnIt, RelationTypeCodes.DependsOn, true),
                (_dependsOnAdded, _added, RelationTypeCodes.DependsOn, true),
                (_apart, _changed, RelationTypeCodes.DependsOn, false),
                (_apart, _changed, RelationTypeCodes.References, true),
            ], waits).ToDictionary(finding => finding.Work.Key, finding => (finding.Effect, finding.Cause));

    private PlanItemChanges Change(Guid[]? changed = null, Guid[]? gone = null, Guid[]? added = null) =>
        new((changed ?? Nothing).ToHashSet(), (gone ?? Nothing).ToHashSet(), (added ?? Nothing).ToHashSet());

    private void AllKindsOfWork()
    {
        Work("builds the change", _changed, _apart);
        Work("builds what is gone", _gone);
        Work("depends on the change", _dependsOnChanged);
        Work("depends further", _dependsFurther);
        Work("the change depends on it", _changedDependsOnIt);
        Work("depends on something new", _dependsOnAdded);
        Work("apart", _apart);
        Work("names nothing");
    }

    [Fact]
    public void Rule04_A_minor_version_holds_up_only_work_whose_own_requirement_changed()
    {
        AllKindsOfWork();
        var effects = Effects(PlanVersionKind.Minor, Change([_changed], [_gone], [_added]));
        Assert.Equal((WorkEffect.ReadsAgain, WorkEffectCause.Changed), effects["builds the change"]);
        Assert.Equal((WorkEffect.Stops, WorkEffectCause.NoLongerInPlan), effects["builds what is gone"]);
        Assert.Equal((WorkEffect.GoesOnAndChecks, WorkEffectCause.DependsOnChange), effects["depends on the change"]);
        Assert.Equal((WorkEffect.GoesOnAndChecks, WorkEffectCause.DependsOnChange), effects["depends further"]);
        Assert.Equal((WorkEffect.GoesOnAndChecks, WorkEffectCause.NamesNothing), effects["names nothing"]);
        foreach (var free in new[] { "the change depends on it", "depends on something new", "apart" })
            Assert.Equal((WorkEffect.GoesOn, WorkEffectCause.NothingChanged), effects[free]);
    }

    [Fact]
    public void Rule04_A_major_version_stops_what_the_change_reaches_and_nothing_else()
    {
        AllKindsOfWork();
        var effects = Effects(PlanVersionKind.Major, Change([_changed], [_gone], [_added]));
        Assert.Equal(["apart", "the change depends on it"], effects.Where(entry => entry.Value.Item1 == WorkEffect.GoesOn).Select(entry => entry.Key).Order());
        Assert.Equal(6, effects.Count(entry => entry.Value.Item1 == WorkEffect.Stops));
    }

    [Fact]
    public void Something_new_in_a_minor_version_reaches_no_running_work()
    {
        AllKindsOfWork();
        Assert.All(Effects(PlanVersionKind.Minor, Change(added: [_added])).Values, effect => Assert.Equal(WorkEffect.GoesOn, effect.Item1));
    }

    [Fact]
    public void Work_that_waits_for_stopped_work_stops_with_it_only_in_a_major_version()
    {
        var stopped = Work("stopped", _changed);
        var next = Work("next", _apart);
        var last = Work("last", _apart);
        Work("free", _apart);
        WorkItemDependency Waits(WorkPackage work, WorkPackage on) =>
            WorkItemDependency.Create(Tenant, Project, new WorkItemId(work.ScopeWorkItemIds[0]), new WorkItemId(on.ScopeWorkItemIds[0]), PrincipalId.New());
        var waits = new[] { Waits(last, next), Waits(next, stopped) };

        var major = Effects(PlanVersionKind.Major, Change([_changed]), waits);
        Assert.Equal((WorkEffect.Stops, WorkEffectCause.WaitsForStoppedWork), major["next"]);
        Assert.Equal((WorkEffect.Stops, WorkEffectCause.WaitsForStoppedWork), major["last"]);
        Assert.Equal(WorkEffect.GoesOn, major["free"].Item1);
        Assert.Equal(WorkEffect.GoesOn, Effects(PlanVersionKind.Minor, Change([_changed]), waits)["last"].Item1);
    }

    [Fact]
    public void A_circle_of_relations_is_followed_once()
    {
        var (one, two, three) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var reached = PlanChangeEffects.Dependents(new HashSet<Guid> { one },
            [(two, one, RelationTypeCodes.DependsOn, true), (three, two, RelationTypeCodes.DependsOn, true), (one, three, RelationTypeCodes.DependsOn, true), (two, three, RelationTypeCodes.Refines, true)]);
        Assert.Equal(new[] { two, three }.Order(), reached.Keys.Order());
        Assert.All(reached.Values, origin => Assert.Equal(one, origin));
    }

    [Fact]
    public void Versions_count_on_from_the_one_before()
    {
        PlanBaseline Lock(int count, int? major = null, int minor = 0) => PlanBaseline.Lock(Tenant, Project, "Sell cakes", [Guid.NewGuid()], [], [], count, major, minor);
        Assert.Equal("3.0", Lock(3).Label);
        var version = Lock(5, 2, 9);
        Assert.Equal("2.9", version.Label);
        Assert.Equal((2, 10), version.Next(PlanVersionKind.Minor));
        Assert.Equal((3, 0), version.Next(PlanVersionKind.Major));
    }

    [Fact]
    public void Work_goes_on_under_the_newest_version_only_when_a_lock_said_so_for_that_version()
    {
        PlanBaseline Lock(int count, int minor, params Guid[] revisions) => PlanBaseline.Lock(Tenant, Project, "Sell cakes", revisions, [], [], count, 1, minor);
        var revision = Guid.NewGuid();
        var (first, second, same, third) = (Lock(1, 0, revision), Lock(2, 1, Guid.NewGuid()), Lock(3, 2), Lock(4, 3, Guid.NewGuid()));
        same = Lock(3, 2, [.. second.ApprovedRevisionIds]);
        var campaign = ExecutionCampaign.Create(Tenant, Project, first.Id.Value, "Build", "Mediated");
        WorkPackage On(string key) => WorkPackage.Create(Tenant, Project, campaign.Id, first.Id.Value, key, key);
        var (kept, stopped) = (On("kept"), On("stopped"));
        var goesOn = PlanRebaseDecision.LetGoOn(Tenant, Project, kept.Id, ImpactAnalysisReportId.New(), second, PrincipalId.New(), "Check it.", asksToCheck: true);

        var now = new PlanInForce(second, [first, second], [goesOn]);
        Assert.True(now.Holds(kept));
        Assert.Equal("Check it.", now.NoteFor(kept));
        Assert.False(now.Holds(stopped));
        Assert.True(now.Holds(campaign, [kept, stopped]));
        Assert.False(now.Holds(campaign, [stopped]));
        Assert.True(new PlanInForce(same, [first, second, same], [goesOn]).Holds(kept));
        Assert.False(new PlanInForce(third, [first, second, same, third], [goesOn]).Holds(kept));
        Assert.True(new PlanInForce(null, [], []).Holds(stopped));
    }

    [Fact]
    public void Only_a_decision_that_asks_for_it_is_confirmed_by_reading()
    {
        PlanRebaseDecision Decide(PlanRebaseDecisionKind kind) => PlanRebaseDecision.Authorize(Tenant, Project, WorkPackageId.New(), ImpactAnalysisReportId.New(), kind, PrincipalId.New(), "Because.");
        var reader = PrincipalId.New();
        Assert.Throws<InvalidOperationException>(() => Decide(PlanRebaseDecisionKind.ContinueUnchanged).ConfirmReadAgain(reader, "Fine."));
        var decision = Decide(PlanRebaseDecisionKind.ContinueAfterContextRefresh);
        Assert.Throws<ArgumentException>(() => decision.ConfirmReadAgain(reader, " "));
        decision.ConfirmReadAgain(reader, " The limit is lower now. ");
        decision.ConfirmReadAgain(PrincipalId.New(), "Something else.");
        Assert.Equal((reader, "The limit is lower now."), (decision.ReadAgainBy, decision.ReadAgainNote));
    }
}
