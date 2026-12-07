using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Tests.Lifecycle;

public sealed class WorkItemTests
{
    [Fact]
    public void LFC_005_creation_separates_planned_reported_verified_and_approved_states()
    {
        var item = Create();

        Assert.Equal(PlannedWorkState.Planned, item.PlannedState);
        Assert.Equal(ReportedExecutionState.NotStarted, item.ReportedState);
        Assert.Equal(WorkVerificationState.Unverified, item.VerificationState);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);
        Assert.Equal(1, item.Version);
    }

    [Fact]
    public void LFC_005_report_does_not_advance_planned_state_or_verification()
    {
        var actor = PrincipalId.New();
        var item = Create();

        var events = item.Report(ReportedExecutionState.Completed, actor, "done", 1);

        Assert.Equal(PlannedWorkState.Planned, item.PlannedState);
        Assert.Equal(ReportedExecutionState.Completed, item.ReportedState);
        Assert.Equal(WorkVerificationState.Unverified, item.VerificationState);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);
        Assert.Single(events);
        Assert.Equal(WorkItemTransitionDimension.Reported, events[0].Dimension);
    }

    [Fact]
    public void LFC_005_verification_and_approval_require_distinct_reviewers()
    {
        var reporter = PrincipalId.New();
        var verifier = PrincipalId.New();
        var approver = PrincipalId.New();
        var item = Create();

        item.Report(ReportedExecutionState.Completed, reporter, "done", 1);
        Assert.Throws<InvalidOperationException>(() =>
            item.Approve(approver, "approve", item.Version));

        item.Verify(verifier, "acceptance evidence checked", item.Version);
        Assert.Equal(WorkVerificationState.Verified, item.VerificationState);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);
        Assert.Throws<InvalidOperationException>(() =>
            item.Approve(verifier, "self approval", item.Version));
        Assert.Throws<InvalidOperationException>(() =>
            item.Approve(reporter, "reporter approval", item.Version));

        var approval = item.Approve(approver, "approved", item.Version);
        Assert.Equal(WorkApprovalState.Approved, item.ApprovalState);
        Assert.Equal(WorkItemTransitionDimension.Approval, approval.Dimension);
    }

    [Fact]
    public void LFC_005_the_reporter_cannot_verify_their_own_work()
    {
        var reporter = PrincipalId.New();
        var verifier = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, reporter, "done", 1);

        Assert.Throws<InvalidOperationException>(() =>
            item.Verify(reporter, "self verification", item.Version));

        var verified = item.Verify(verifier, "checked", item.Version);
        Assert.Equal(WorkVerificationState.Verified, item.VerificationState);
        Assert.Equal(WorkItemTransitionDimension.Verification, verified.Dimension);
    }

    [Fact]
    public void LFC_005_a_rejected_approval_can_be_reopened_and_approved_after_rework()
    {
        var reporter = PrincipalId.New();
        var verifier = PrincipalId.New();
        var approver = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, reporter, "done", 1);
        item.Verify(verifier, "checked", item.Version);
        item.RejectApproval(approver, "does not meet the criterion", item.Version);
        Assert.Equal(WorkApprovalState.Rejected, item.ApprovalState);

        // Without reopening, approval can never be reached again: Approve requires Pending.
        Assert.Throws<InvalidOperationException>(() => item.Approve(approver, "retry", item.Version));

        // Reworking (any report, even unchanged) reopens approval instead of leaving it stuck Rejected.
        var transitions = item.Report(ReportedExecutionState.InProgress, reporter, "reworking", item.Version);
        Assert.Contains(transitions, t => t.Dimension == WorkItemTransitionDimension.Approval);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);

        item.Report(ReportedExecutionState.Completed, reporter, "done again", item.Version);
        item.Verify(verifier, "checked again", item.Version);
        var approved = item.Approve(approver, "now it meets the criterion", item.Version);
        Assert.Equal(WorkApprovalState.Approved, item.ApprovalState);
        Assert.Equal(WorkItemTransitionDimension.Approval, approved.Dimension);
    }

    [Fact]
    public void Cancelling_ends_the_claim_and_nothing_more_can_be_said_about_the_work()
    {
        var agent = PrincipalId.New();
        var soon = DateTimeOffset.UtcNow.AddMinutes(30);
        var item = Create();
        item.StartWork(agent, "mine", item.Version, soon, soon);

        Assert.Equal(2, item.Cancel(PrincipalId.New(), "not needed", item.Version).Count);
        Assert.Equal((ReportedExecutionState.NotStarted, null, null), (item.ReportedState, item.ReportedBy, item.ClaimId));
        Assert.Throws<InvalidOperationException>(() => item.Touch(agent, "still here", item.Version));
        Assert.Throws<InvalidOperationException>(() => item.Report(ReportedExecutionState.Completed, agent, "done", item.Version));

        item.ChangePlannedState(PlannedWorkState.Planned, agent, "needed after all", item.Version);
        item.StartWork(agent, "mine", item.Version, soon, soon);
        Assert.Single(Create().Cancel(agent, "nobody had it", 1));
    }

    [Fact]
    public void Giving_work_back_counts_until_it_is_finished_or_a_person_steps_in()
    {
        var agent = PrincipalId.New();
        var soon = DateTimeOffset.UtcNow.AddMinutes(30);
        var item = Create();
        void Take() => item.StartWork(agent, "mine", item.Version, soon, soon);
        void GiveBack(bool cannotDo) => item.Release(agent, "back", item.Version, mayReleaseAny: false, cannotDo);

        Take(); GiveBack(cannotDo: true); Take(); GiveBack(cannotDo: false); Take(); GiveBack(cannotDo: true);
        Assert.Equal(2, item.GiveBackCount);
        item.Release(PrincipalId.New(), "try again", item.Version, mayReleaseAny: true);
        Assert.Equal(0, item.GiveBackCount);
        // There is nothing to offer again, and nobody has it.
        Assert.Throws<InvalidOperationException>(() => item.Release(PrincipalId.New(), "again", item.Version, mayReleaseAny: true));

        Take(); GiveBack(cannotDo: true); Take();
        item.Report(ReportedExecutionState.Completed, agent, "done", item.Version);
        Assert.Equal(0, item.GiveBackCount);
    }

    [Fact]
    public void Where_the_project_allows_it_the_one_who_checked_may_approve_but_the_one_who_built_it_never()
    {
        var builder = PrincipalId.New();
        var reviewer = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, builder, "done", item.Version);
        item.Verify(reviewer, "checked", item.Version);

        Assert.Contains("settings", Assert.Throws<InvalidOperationException>(() => item.Approve(reviewer, "fine", item.Version)).Message);
        Assert.Throws<InvalidOperationException>(() => item.Approve(builder, "fine", item.Version, verifierMayApprove: true));

        item.Approve(reviewer, "fine", item.Version, verifierMayApprove: true);
        Assert.Equal(WorkApprovalState.Approved, item.ApprovalState);
        Assert.Equal(item.VerifiedBy, item.ApprovedBy);
    }

    [Fact]
    public void A_reviewer_sends_finished_work_back_to_the_pool_and_what_was_checked_no_longer_counts()
    {
        var reviewer = PrincipalId.New();
        var item = Create();
        Assert.Throws<InvalidOperationException>(() => item.SendBack(reviewer, "nothing to send back", item.Version));
        item.Report(ReportedExecutionState.Completed, PrincipalId.New(), "done", item.Version);
        item.Verify(PrincipalId.New(), "checked", item.Version);

        var changes = item.SendBack(reviewer, "Sundays are missing", item.Version);

        Assert.Equal(ReportedExecutionState.NotStarted, item.ReportedState);
        Assert.Equal(WorkVerificationState.Unverified, item.VerificationState);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);
        Assert.Null(item.ReportedBy);
        Assert.Equal("Sundays are missing", changes[^1].Reason);
        Assert.All(changes, change => Assert.Equal(reviewer, change.ActorId));
    }

    [Fact]
    public void LFC_005_changed_execution_invalidates_verification_and_approval_with_audit_events()
    {
        var reporter = PrincipalId.New();
        var verifier = PrincipalId.New();
        var approver = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, reporter, "done", 1);
        item.Verify(verifier, "verified", item.Version);
        item.Approve(approver, "approved", item.Version);

        var transitions = item.Report(ReportedExecutionState.InProgress, reporter, "reopened", item.Version);

        Assert.Equal(3, transitions.Count);
        Assert.Equal(WorkVerificationState.Unverified, item.VerificationState);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);
        Assert.Equal(new[]
        {
            WorkItemTransitionDimension.Reported,
            WorkItemTransitionDimension.Verification,
            WorkItemTransitionDimension.Approval,
        }, transitions.Select(transition => transition.Dimension));
        Assert.Equal(item.Version, transitions[^1].Version);
    }

    [Fact]
    public void LFC_005_stale_versions_and_illegal_state_transitions_are_rejected()
    {
        var item = Create();
        var actor = PrincipalId.New();

        var first = item.ChangePlannedState(PlannedWorkState.Ready, actor, "ready", 1);
        Assert.Equal(2, first.Version);
        Assert.Throws<WorkItemConcurrencyException>(() =>
            item.ChangePlannedState(PlannedWorkState.InProgress, actor, "stale", 1));
        // Ready can be re-planned back to Planned, but work in progress cannot jump back to Planned.
        item.ChangePlannedState(PlannedWorkState.InProgress, actor, "started", item.Version);
        Assert.Throws<InvalidOperationException>(() =>
            item.ChangePlannedState(PlannedWorkState.Planned, actor, "reopen plan", item.Version));
    }

    [Fact]
    public void LFC_006_a_transition_records_actor_time_and_reason()
    {
        var actor = PrincipalId.New();
        var item = Create();
        var before = DateTimeOffset.UtcNow;

        var transition = item.ChangePlannedState(PlannedWorkState.Ready, actor, "ready for work", 1);

        Assert.Equal(actor, transition.ActorId);
        Assert.Equal("ready for work", transition.Reason);
        Assert.InRange(transition.RecordedAt, before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Throws<ArgumentException>(() =>
            item.ChangePlannedState(PlannedWorkState.InProgress, actor, " ", item.Version));
    }

    [Fact]
    public void LFC_005_dependency_cannot_reference_the_same_work_item()
    {
        var itemId = WorkItemId.New();
        Assert.Throws<ArgumentException>(() => WorkItemDependency.Create(
            new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()), itemId, itemId, PrincipalId.New()));
    }

    [Fact]
    public void Only_the_holder_can_record_progress_on_work_in_progress()
    {
        var holder = PrincipalId.New();
        var item = Create();

        Assert.Throws<InvalidOperationException>(() => item.Touch(holder, "still going", 1));
        item.Report(ReportedExecutionState.InProgress, holder, "claimed", 1);

        var version = item.Version;
        var touch = item.Touch(holder, "halfway through the endpoint", version);
        Assert.Equal(version + 1, item.Version);
        Assert.Equal("InProgress", touch.FromState);
        Assert.Equal("InProgress", touch.ToState);
        Assert.Equal(holder, item.ReportedBy);

        Assert.Throws<InvalidOperationException>(() => item.Touch(PrincipalId.New(), "not mine", item.Version));
        Assert.Throws<ArgumentException>(() => item.Touch(holder, " ", item.Version));
    }

    [Fact]
    public void Reclaiming_work_moves_the_holder_and_counts_the_takeover()
    {
        var first = PrincipalId.New();
        var second = PrincipalId.New();
        var item = Create();

        // Free work cannot be taken over, and an agent cannot take over its own work.
        Assert.Throws<InvalidOperationException>(() => item.Reclaim(second, "stale", 1));
        item.Report(ReportedExecutionState.InProgress, first, "claimed", 1);
        Assert.Throws<InvalidOperationException>(() => item.Reclaim(first, "stale", item.Version));

        var transition = item.Reclaim(second, "No progress for 61 minutes", item.Version);
        Assert.Equal(second, item.ReportedBy);
        Assert.Equal(1, item.ReclaimCount);
        Assert.Equal(ReportedExecutionState.InProgress, item.ReportedState);
        Assert.Equal(second, transition.ActorId);
        Assert.Contains("61 minutes", transition.Reason, StringComparison.Ordinal);

        // The previous holder has lost the claim and can no longer record progress on it.
        Assert.Throws<InvalidOperationException>(() => item.Touch(first, "still here", item.Version));

        item.Reclaim(first, "Quiet again", item.Version);
        Assert.Equal(2, item.ReclaimCount);
    }

    [Fact]
    public void Releasing_work_returns_it_to_the_pool_for_the_holder_or_a_reviewer_only()
    {
        var holder = PrincipalId.New();
        var stranger = PrincipalId.New();
        var item = Create();

        Assert.Throws<InvalidOperationException>(() => item.Release(holder, "not started", 1, mayReleaseAny: false));
        item.Report(ReportedExecutionState.InProgress, holder, "claimed", 1);
        item.Reclaim(stranger, "stale", item.Version);

        // The original holder no longer holds it, so they cannot release it; a reviewer can release anyone's.
        Assert.Throws<InvalidOperationException>(() => item.Release(holder, "give up", item.Version, mayReleaseAny: false));
        var released = item.Release(PrincipalId.New(), "Agent stopped responding", item.Version, mayReleaseAny: true);

        Assert.Equal(ReportedExecutionState.NotStarted, item.ReportedState);
        Assert.Null(item.ReportedBy);
        Assert.Equal(0, item.ReclaimCount);
        Assert.Equal("NotStarted", released.ToState);

        // Once back in the pool it can be claimed afresh.
        item.Report(ReportedExecutionState.InProgress, holder, "claimed again", item.Version);
        Assert.Equal(holder, item.ReportedBy);
        Assert.Equal(0, item.ReclaimCount);
    }

    [Fact]
    public void Taking_work_commits_to_an_estimate_that_only_that_claim_carries()
    {
        var holder = PrincipalId.New();
        var item = Create();
        var from = DateTimeOffset.UtcNow.AddMinutes(10);
        var by = DateTimeOffset.UtcNow.AddMinutes(30);

        // The window must be ordered and still ahead of us.
        Assert.Throws<ArgumentException>(() => item.StartWork(holder, "claimed", 1, by, from));
        Assert.Throws<ArgumentException>(() => item.StartWork(holder, "claimed", 1, from.AddHours(-2), from.AddHours(-1)));
        Assert.Null(item.EstimatedFinishBy);

        item.StartWork(holder, "claimed", 1, from, by);
        Assert.Equal(ReportedExecutionState.InProgress, item.ReportedState);
        Assert.Equal(from, item.EstimatedFinishFrom);
        Assert.Equal(by, item.EstimatedFinishBy);

        // A plain report ends the claim's promise: reopening later does not inherit an old deadline.
        item.Report(ReportedExecutionState.Completed, holder, "done", item.Version);
        Assert.Null(item.EstimatedFinishBy);
        item.Report(ReportedExecutionState.InProgress, holder, "reopened", item.Version);
        Assert.Null(item.EstimatedFinishFrom);
        Assert.Null(item.EstimatedFinishBy);
    }

    [Fact]
    public void A_heartbeat_moves_the_deadline_only_when_it_carries_a_new_estimate()
    {
        var holder = PrincipalId.New();
        var item = Create();
        var by = DateTimeOffset.UtcNow.AddMinutes(30);
        item.StartWork(holder, "claimed", 1, by.AddMinutes(-20), by);

        item.Touch(holder, "progress only", item.Version);
        Assert.Equal(by, item.EstimatedFinishBy);

        var later = DateTimeOffset.UtcNow.AddMinutes(90);
        item.Touch(holder, "needs longer", item.Version, later.AddMinutes(-30), later);
        Assert.Equal(later, item.EstimatedFinishBy);
        Assert.Equal(later.AddMinutes(-30), item.EstimatedFinishFrom);

        Assert.Throws<ArgumentException>(() =>
            item.Touch(holder, "bad window", item.Version, later, later.AddMinutes(-5)));
    }

    [Fact]
    public void A_takeover_brings_the_new_holders_own_estimate_and_release_clears_it()
    {
        var first = PrincipalId.New();
        var second = PrincipalId.New();
        var item = Create();
        item.StartWork(first, "claimed", 1, DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow.AddMinutes(10));

        var newBy = DateTimeOffset.UtcNow.AddMinutes(45);
        item.Reclaim(second, "stale", item.Version, newBy.AddMinutes(-15), newBy);
        Assert.Equal(second, item.ReportedBy);
        Assert.Equal(newBy, item.EstimatedFinishBy);

        item.Release(second, "cannot finish", item.Version, mayReleaseAny: false);
        Assert.Null(item.EstimatedFinishBy);
        Assert.Null(item.EstimatedFinishFrom);
    }

    private static WorkItem Create() =>
        WorkItem.Create(new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()),
            "DW-1", "Implement endpoint", "Work item description", null, null, null,
            WorkPriority.Normal, PrincipalId.New());
}
