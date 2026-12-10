using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Tests.Lifecycle;

public sealed class MilestoneReplanTests
{
    [Fact]
    public void Replanning_changes_the_title_and_due_date_and_a_repeat_changes_nothing()
    {
        var milestone = Milestone.Create(new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()),
            "M1", "Foundation", null, PrincipalId.New());
        var due = DateTimeOffset.UtcNow.AddDays(4);

        Assert.Throws<WorkItemConcurrencyException>(() => milestone.Replan("Later", due, 9));
        Assert.Throws<ArgumentException>(() => milestone.Replan(" ", due, milestone.Version));
        Assert.Throws<ArgumentException>(() => milestone.Replan(new string('t', 201), due, milestone.Version));

        Assert.True(milestone.Replan("Later", due, milestone.Version));
        Assert.Equal("Later", milestone.Title);
        Assert.Equal(due, milestone.DueAt);
        Assert.Equal(2, milestone.Version);

        Assert.False(milestone.Replan("Later", due, milestone.Version));
        Assert.Equal(2, milestone.Version);
    }

    [Fact]
    public void A_cancelled_milestone_can_be_brought_back_into_the_plan()
    {
        var actor = PrincipalId.New();
        var milestone = Milestone.Create(new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()),
            "M1", "Foundation", null, actor);

        milestone.ChangeState(MilestoneState.Cancelled, actor, "not this release", 1);
        Assert.Throws<InvalidOperationException>(() =>
            milestone.ChangeState(MilestoneState.Completed, actor, "skip ahead", milestone.Version));
        Assert.Throws<ArgumentException>(() =>
            milestone.ChangeState(MilestoneState.Planned, actor, " ", milestone.Version));

        milestone.ChangeState(MilestoneState.Planned, actor, "back in", milestone.Version);
        Assert.Equal(MilestoneState.Planned, milestone.State);
    }
}
