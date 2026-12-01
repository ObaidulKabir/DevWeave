using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Tests.Lifecycle;

public sealed class WorkClaimsTests
{
    // Deadline in 10 minutes. Overdue until 15 minutes past it, stale until 60, then a person decides.
    private static readonly WorkClaimPolicy Policy = new(
        staleAfter: TimeSpan.FromMinutes(60),
        escalateAfter: TimeSpan.FromHours(4),
        maxReclaims: 2,
        overdueGrace: TimeSpan.FromMinutes(15),
        escalateGrace: TimeSpan.FromMinutes(60),
        maxEstimate: TimeSpan.FromHours(8));

    [Fact]
    public void Work_nobody_holds_has_no_claim()
    {
        var item = NewItem();

        Assert.Equal(WorkClaimState.None, WorkClaims.Describe(item, Policy, DateTimeOffset.UtcNow).State);
    }

    [Fact]
    public void A_claim_is_judged_against_the_deadline_its_holder_promised()
    {
        var item = Claimed(minutesToDeadline: 10);
        var deadline = item.EstimatedFinishBy!.Value;

        Assert.Equal(WorkClaimState.Held, State(item, deadline.AddMinutes(-1)));
        Assert.Equal(WorkClaimState.Overdue, State(item, deadline.AddMinutes(1)));
        Assert.Equal(WorkClaimState.Overdue, State(item, deadline.AddMinutes(14)));
        Assert.Equal(WorkClaimState.Stale, State(item, deadline.AddMinutes(16)));
        Assert.Equal(WorkClaimState.Stale, State(item, deadline.AddMinutes(59)));
        Assert.Equal(WorkClaimState.NeedsAttention, State(item, deadline.AddMinutes(61)));
    }

    [Fact]
    public void Work_that_keeps_going_quiet_goes_to_a_person_once_it_was_taken_over_enough_times()
    {
        var item = Claimed(minutesToDeadline: 10);
        var second = PrincipalId.New();
        var third = PrincipalId.New();

        // After two takeovers the next time it goes stale it is no longer handed to another agent.
        item.Reclaim(second, "stale", item.Version, DateTimeOffset.UtcNow.AddMinutes(1), DateTimeOffset.UtcNow.AddMinutes(10));
        item.Reclaim(third, "stale again", item.Version, DateTimeOffset.UtcNow.AddMinutes(1), DateTimeOffset.UtcNow.AddMinutes(10));
        var deadline = item.EstimatedFinishBy!.Value;

        Assert.Equal(2, item.ReclaimCount);
        Assert.Equal(WorkClaimState.Overdue, State(item, deadline.AddMinutes(5)));
        Assert.Equal(WorkClaimState.NeedsAttention, State(item, deadline.AddMinutes(16)));
    }

    [Fact]
    public void Work_claimed_without_an_estimate_falls_back_to_idle_time()
    {
        var item = NewItem();
        item.Report(ReportedExecutionState.InProgress, PrincipalId.New(), "started", 1);
        var changed = item.UpdatedAt;

        Assert.Null(item.EstimatedFinishBy);
        Assert.Equal(WorkClaimState.Held, State(item, changed.AddMinutes(30)));
        Assert.Equal(WorkClaimState.Stale, State(item, changed.AddMinutes(61)));
        Assert.Equal(WorkClaimState.NeedsAttention, State(item, changed.AddHours(5)));
    }

    [Fact]
    public void The_policy_refuses_settings_that_would_escalate_before_they_warn()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkClaimPolicy(TimeSpan.FromHours(2), TimeSpan.FromHours(1), 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkClaimPolicy(
            TimeSpan.FromMinutes(60), TimeSpan.FromHours(4), 2, overdueGrace: TimeSpan.FromMinutes(30), escalateGrace: TimeSpan.FromMinutes(10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkClaimPolicy(TimeSpan.Zero, TimeSpan.FromHours(1), 2));
    }

    private static WorkClaimState State(WorkItem item, DateTimeOffset now) =>
        WorkClaims.Describe(item, Policy, now).State;

    private static WorkItem NewItem() =>
        WorkItem.Create(new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()), "DW-1", "Implement endpoint",
            "Description", null, null, null, WorkPriority.Normal, PrincipalId.New());

    private static WorkItem Claimed(int minutesToDeadline)
    {
        var item = NewItem();
        var now = DateTimeOffset.UtcNow;
        item.StartWork(PrincipalId.New(), "claimed", 1, now.AddMinutes(minutesToDeadline / 2), now.AddMinutes(minutesToDeadline));
        return item;
    }
}
