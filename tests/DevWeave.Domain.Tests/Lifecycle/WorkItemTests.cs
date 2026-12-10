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

    [Fact]
    public void A_heartbeat_cannot_leave_the_earliest_finish_after_the_new_deadline()
    {
        var holder = PrincipalId.New();
        var item = Create();
        var early = DateTimeOffset.UtcNow.AddMinutes(50);
        var late = DateTimeOffset.UtcNow.AddMinutes(80);
        item.StartWork(holder, "claimed", 1, early, late);

        var sooner = DateTimeOffset.UtcNow.AddMinutes(20);
        item.Touch(holder, "bringing it forward", item.Version, finishBy: sooner);

        Assert.Equal(sooner, item.EstimatedFinishFrom);
        Assert.Equal(sooner, item.EstimatedFinishBy);
    }

    [Fact]
    public void A_takeover_without_a_new_estimate_clears_the_previous_promise()
    {
        var first = PrincipalId.New();
        var second = PrincipalId.New();
        var item = Create();
        item.StartWork(first, "claimed", 1, DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow.AddMinutes(20));

        item.Reclaim(second, "stale", item.Version);

        Assert.Equal(second, item.ReportedBy);
        Assert.Null(item.EstimatedFinishFrom);
        Assert.Null(item.EstimatedFinishBy);
    }

    [Fact]
    public void Creation_refuses_a_blank_or_oversized_field_and_an_unknown_priority()
    {
        var tenant = new TenantId(Guid.NewGuid());
        var project = new ProjectId(Guid.NewGuid());
        var actor = PrincipalId.New();

        Assert.Throws<ArgumentException>(() => WorkItem.Create(tenant, project, " ", "Title", "Body", null, null, null, WorkPriority.Normal, actor));
        Assert.Throws<ArgumentException>(() => WorkItem.Create(tenant, project, new string('k', 101), "Title", "Body", null, null, null, WorkPriority.Normal, actor));
        Assert.Throws<ArgumentException>(() => WorkItem.Create(tenant, project, "K", " ", "Body", null, null, null, WorkPriority.Normal, actor));
        Assert.Throws<ArgumentException>(() => WorkItem.Create(tenant, project, "K", new string('t', 201), "Body", null, null, null, WorkPriority.Normal, actor));
        Assert.Throws<ArgumentNullException>(() => WorkItem.Create(tenant, project, "K", "Title", null!, null, null, null, WorkPriority.Normal, actor));
        Assert.Throws<ArgumentException>(() => WorkItem.Create(tenant, project, "K", "Title", new string('d', 4001), null, null, null, WorkPriority.Normal, actor));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkItem.Create(tenant, project, "K", "Title", "Body", null, null, null, (WorkPriority)99, actor));

        var created = WorkItem.Create(tenant, project, "K", "Title", new string('d', 4000), null, null, null, WorkPriority.Low, actor);
        Assert.Equal(4000, created.Description.Length);
    }

    [Fact]
    public void Replanning_changes_the_plan_without_touching_reported_work_and_a_repeat_changes_nothing()
    {
        var actor = PrincipalId.New();
        var owner = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, actor, "done", 1);
        var reportedVersion = item.Version;
        var due = DateTimeOffset.UtcNow.AddDays(3);

        Assert.Throws<WorkItemConcurrencyException>(() =>
            item.Replan("New title", "New body", null, owner, due, WorkPriority.High, actor, "scope grew", 1));
        Assert.Throws<ArgumentException>(() =>
            item.Replan(" ", "New body", null, owner, due, WorkPriority.High, actor, "scope grew", item.Version));
        Assert.Throws<ArgumentException>(() =>
            item.Replan("New title", new string('d', 4001), null, null, null, WorkPriority.High, actor, "scope grew", item.Version));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            item.Replan("New title", "New body", null, null, null, (WorkPriority)99, actor, "scope grew", item.Version));
        Assert.Throws<ArgumentException>(() =>
            item.Replan("New title", "New body", null, null, null, WorkPriority.High, actor, " ", item.Version));

        var change = item.Replan("New title", "New body", null, owner, due, WorkPriority.High, actor, "scope grew", item.Version);

        Assert.NotNull(change);
        Assert.Equal(WorkItemTransitionDimension.Details, change.Dimension);
        Assert.Equal("New title", item.Title);
        Assert.Equal("New body", item.Description);
        Assert.Equal(owner, item.OwnerId);
        Assert.Equal(due, item.DueAt);
        Assert.Equal(WorkPriority.High, item.Priority);
        Assert.Equal(ReportedExecutionState.Completed, item.ReportedState);
        Assert.Equal(reportedVersion + 1, item.Version);

        Assert.Null(item.Replan("New title", "New body", null, owner, due, WorkPriority.High, actor, "again", item.Version));
        Assert.Equal(reportedVersion + 1, item.Version);
    }

    [Fact]
    public void A_check_and_a_rejection_cannot_be_repeated_and_failed_work_can_be_sent_back()
    {
        var builder = PrincipalId.New();
        var reviewer = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, builder, "done", 1);
        item.Verify(reviewer, "checked", item.Version);
        Assert.Throws<InvalidOperationException>(() => item.Verify(PrincipalId.New(), "again", item.Version));

        item.Approve(PrincipalId.New(), "fine", item.Version);
        Assert.Throws<InvalidOperationException>(() => item.Approve(PrincipalId.New(), "again", item.Version));

        var rejected = Create();
        Assert.Throws<InvalidOperationException>(() => rejected.RejectApproval(reviewer, "no", 1));
        rejected.Report(ReportedExecutionState.Completed, builder, "done", 1);
        rejected.Verify(reviewer, "checked", rejected.Version);
        rejected.RejectApproval(PrincipalId.New(), "not acceptable", rejected.Version);
        Assert.Throws<InvalidOperationException>(() => rejected.RejectApproval(reviewer, "again", rejected.Version));
        var sentBack = rejected.SendBack(reviewer, "try another way", rejected.Version);
        Assert.Equal(ReportedExecutionState.NotStarted, rejected.ReportedState);
        Assert.Equal(WorkApprovalState.Pending, rejected.ApprovalState);
        Assert.Contains(sentBack, change => change.ToState == "NotStarted");

        var failed = Create();
        failed.Report(ReportedExecutionState.Failed, builder, "could not", 1);
        Assert.Throws<InvalidOperationException>(() => failed.Verify(reviewer, "a failure is not finished work", failed.Version));
        var sent = failed.SendBack(reviewer, "try another way", failed.Version);
        Assert.Equal(ReportedExecutionState.NotStarted, failed.ReportedState);
        Assert.Contains(sent, change => change.ToState == "NotStarted");

        var planned = Create();
        planned.ChangePlannedState(PlannedWorkState.Cancelled, builder, "drop", 1);
        planned.ChangePlannedState(PlannedWorkState.Planned, builder, "bring it back", planned.Version);
        Assert.Equal(PlannedWorkState.Planned, planned.PlannedState);
    }

    [Fact]
    public void A_changed_requirement_reopens_verification_and_keeps_the_completion_report()
    {
        var builder = PrincipalId.New();
        var reviewer = PrincipalId.New();
        var owner = PrincipalId.New();
        var item = Create();
        item.Report(ReportedExecutionState.Completed, builder, "done", 1);
        item.Verify(reviewer, "checked", item.Version);
        item.Approve(owner, "accepted", item.Version);

        var reopened = item.RequireReverification(owner, "The locked knowledge changed.", item.Version);

        Assert.Equal(ReportedExecutionState.Completed, item.ReportedState);
        Assert.Equal(WorkVerificationState.Unverified, item.VerificationState);
        Assert.Equal(WorkApprovalState.Pending, item.ApprovalState);
        Assert.Null(item.VerifiedBy);
        Assert.Null(item.ApprovedBy);
        Assert.Equal(2, reopened.Count);
    }

    private static WorkItem Create() =>
        WorkItem.Create(new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()),
            "DW-1", "Implement endpoint", "Work item description", null, null, null,
            WorkPriority.Normal, PrincipalId.New());
}
