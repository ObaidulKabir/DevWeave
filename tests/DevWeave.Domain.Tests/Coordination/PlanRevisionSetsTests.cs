using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Tests.Coordination;

public sealed class PlanRevisionSetsTests
{
    [Fact]
    public void Equal_revision_sets_match_regardless_of_order()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        Assert.True(PlanRevisionSets.Equal([first, second], [second, first]));
        Assert.True(PlanRevisionSets.Equal([], []));
    }

    [Fact]
    public void A_revision_that_was_added_or_removed_is_a_different_plan()
    {
        var kept = Guid.NewGuid();
        var extra = Guid.NewGuid();

        Assert.False(PlanRevisionSets.Equal([kept], [kept, extra]));
        Assert.False(PlanRevisionSets.Equal([kept, extra], [extra]));
    }

    [Fact]
    public void Revoke_ends_an_active_lease_so_it_cannot_be_renewed()
    {
        var lease = TaskLease.Acquire(
            TenantId.New(),
            ProjectId.New(),
            WorkPackageId.New(),
            new RuntimeId(Guid.NewGuid()),
            "src/app",
            fence: 4,
            TimeSpan.FromMinutes(10));

        lease.Revoke();

        Assert.Equal(LeaseStatus.Revoked, lease.Status);
        Assert.Throws<InvalidOperationException>(() => lease.Revoke());
        Assert.Throws<InvalidOperationException>(() => lease.Renew(4, DateTimeOffset.UtcNow.AddMinutes(5)));
    }

    [Fact]
    public void A_continuation_can_be_placed_on_a_new_campaign()
    {
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var oldCampaign = ExecutionCampaign.Create(tenant, project, Guid.NewGuid(), "old", "Mediated");
        var newCampaign = ExecutionCampaign.Create(tenant, project, Guid.NewGuid(), "new", "Mediated");
        var predecessor = WorkPackage.Create(
            tenant, project, oldCampaign.Id, oldCampaign.BaselineId, "pkg", "implement",
            scopeRevisionIds: [Guid.NewGuid()]);

        var continuation = WorkPackage.CreateContinuation(
            predecessor, Guid.NewGuid(), "pkg.v2", newCampaign.Id);

        Assert.Equal(newCampaign.Id, continuation.CampaignId);
        Assert.Equal(predecessor.Id, continuation.PredecessorWorkPackageId);
        Assert.Equal(predecessor.ScopeRevisionIds, continuation.ScopeRevisionIds);
        Assert.Equal(WorkPackageStatus.Available, continuation.Status);
    }
}
