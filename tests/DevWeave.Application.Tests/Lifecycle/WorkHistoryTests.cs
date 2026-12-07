using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Tests.Lifecycle;

/// <summary>The history is told as what people and agents did. Studio has the same cases in web/studio/tests/work-page.test.tsx.</summary>
public sealed class WorkHistoryTests
{
    private readonly WorkItem _item = WorkItem.Create(TenantId.New(), ProjectId.New(), "W-1", "Place an order", "Do it", null, null, null,
        WorkPriority.Normal, PrincipalId.New());
    private readonly List<WorkItemTransition> _changes = [];
    private readonly PrincipalId _agent = PrincipalId.New();
    private readonly PrincipalId _person = PrincipalId.New();

    [Fact]
    public void Sending_work_back_is_one_thing_a_person_did()
    {
        _changes.AddRange(_item.StartWork(_agent, "Claimed through claim_next_ready_work_item. Estimated 5-30 minutes.", _item.Version,
            DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow.AddMinutes(30)));
        _changes.Add(_item.Touch(_agent, "Half way.", _item.Version));
        _changes.AddRange(_item.Report(ReportedExecutionState.Completed, _agent, "All tests pass.", _item.Version));
        _changes.Add(_item.Verify(_person, "Tried it.", _item.Version));
        _changes.AddRange(_item.SendBack(_person, "Sundays are missing.", _item.Version));

        var told = WorkHistory.Tell(_changes);

        Assert.Equal([WorkEventKind.Started, WorkEventKind.Progress, WorkEventKind.Finished, WorkEventKind.Checked, WorkEventKind.SentBack],
            told.Select(entry => entry.Kind));
        Assert.Equal("Sundays are missing.", told[^1].Reason);
        Assert.Equal(_person, told[^1].Actor);
        // Tool names are for the system, not for whoever reads this.
        Assert.Equal("Estimated 5-30 minutes.", told[0].Reason);
    }

    [Fact]
    public void Cancelling_is_one_thing_and_taking_away_is_not_giving_back()
    {
        var soon = DateTimeOffset.UtcNow.AddMinutes(30);
        void Take() => _changes.AddRange(_item.StartWork(_agent, "Mine.", _item.Version, soon, soon));
        Take();
        _changes.Add(_item.Release(_person, "It is wrong.", _item.Version, mayReleaseAny: true));
        Take();
        _changes.Add(_item.Release(_agent, "I cannot.", _item.Version, mayReleaseAny: false, cannotDo: true));
        _changes.Add(_item.Release(_person, "You can now.", _item.Version, mayReleaseAny: true));
        Take();
        _changes.AddRange(_item.Cancel(_person, "Not needed.", _item.Version));

        Assert.Equal([WorkEventKind.Started, WorkEventKind.TakenAway, WorkEventKind.Started, WorkEventKind.GivenBack, WorkEventKind.OfferedAgain,
            WorkEventKind.Started, WorkEventKind.Cancelled], WorkHistory.Tell(_changes).Select(entry => entry.Kind));
    }

    [Fact]
    public void Taking_over_is_not_mistaken_for_progress_and_giving_back_not_for_sending_back()
    {
        var other = PrincipalId.New();
        var soon = DateTimeOffset.UtcNow.AddMinutes(30);
        _changes.AddRange(_item.StartWork(other, "Mine.", _item.Version, soon, soon));
        _changes.AddRange(_item.Report(ReportedExecutionState.Blocked, other, "No access.", _item.Version));
        _changes.AddRange(_item.Report(ReportedExecutionState.InProgress, other, "Access arrived.", _item.Version));
        _changes.Add(_item.Release(other, "Out of time.", _item.Version, mayReleaseAny: false));

        Assert.Equal([WorkEventKind.Started, WorkEventKind.Stuck, WorkEventKind.Started, WorkEventKind.GivenBack],
            WorkHistory.Tell(_changes).Select(entry => entry.Kind));
    }
}
