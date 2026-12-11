using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.SourceControl;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Tests.SourceControl;

/// <summary>An agent reports once, on what it took: the work package, or the work items it stands for.</summary>
public sealed class ReportedWorkTests
{
    private static WorkItem Item(string key, ReportedExecutionState? state = null)
    {
        var item = WorkItem.Create(TenantId.New(), ProjectId.New(), key, $"Build {key}", "Done when it works.", null, null, null, WorkPriority.Normal, PrincipalId.New());
        if (state is { } said)
            item.Report(said, PrincipalId.New(), "Because.", item.Version);
        return item;
    }

    private static WorkthroughView Report(string kind, int minutes) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), kind, "Outcome", "", kind == "Blocked" ? "No access." : null, [], null, DateTimeOffset.UtcNow.AddMinutes(minutes));

    private static readonly ReportedExecutionState Done = ReportedExecutionState.Completed;

    [Fact]
    public void Either_report_says_that_it_works()
    {
        Assert.False(MergeReadiness.Reported(null, []).Met);
        Assert.False(MergeReadiness.Reported(null, [Item("W-1")]).Met);
        Assert.True(MergeReadiness.Reported(Report("Succeeded", -5), []).Met);
        Assert.True(MergeReadiness.Reported(Report("Succeeded", -5), [Item("W-1")]).Met);
        Assert.True(MergeReadiness.Reported(null, [Item("W-1", Done), Item("W-2", Done)]).Met);
    }

    [Fact]
    public void Work_items_count_only_when_all_of_them_are_finished()
    {
        var half = MergeReadiness.Reported(null, [Item("W-1", Done), Item("W-2")]);
        Assert.Equal((false, "Its agent reported 1 of 2 pieces of it finished."), (half.Met, half.Says));
        var stuck = MergeReadiness.Reported(null, [Item("W-1", Done), Item("W-2", ReportedExecutionState.Blocked)]);
        Assert.Equal((false, "Its agent reported that W-2 is stuck."), (stuck.Met, stuck.Says));
    }

    [Fact]
    public void The_newest_report_wins_when_they_do_not_agree()
    {
        Assert.True(MergeReadiness.Reported(Report("Blocked", -5), [Item("W-1", Done)]).Met);
        Assert.Equal("Its agent is stuck: No access.", MergeReadiness.Reported(Report("Blocked", 5), [Item("W-1", Done)]).Says);
        Assert.False(MergeReadiness.Reported(Report("Succeeded", -5), [Item("W-1", ReportedExecutionState.Failed)]).Met);
        Assert.True(MergeReadiness.Reported(Report("Succeeded", 5), [Item("W-1", ReportedExecutionState.Blocked)]).Met);
    }
}
