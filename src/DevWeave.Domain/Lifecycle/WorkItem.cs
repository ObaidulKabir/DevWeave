using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Lifecycle;

/// <summary>
/// A project work item whose planned, reported, verified and approved states remain independent
/// (SRS LFC-003..006). Every state change returns an immutable transition for same-transaction storage.
/// </summary>
public sealed class WorkItem
{
    public WorkItemId Id { get; }
    public TenantId TenantId { get; }
    public ProjectId ProjectId { get; }
    public string Key { get; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public MilestoneId? MilestoneId { get; private set; }
    public PrincipalId? OwnerId { get; private set; }
    public DateTimeOffset? DueAt { get; private set; }
    public WorkPriority Priority { get; private set; }
    public PlannedWorkState PlannedState { get; private set; }
    public ReportedExecutionState ReportedState { get; private set; }
    public WorkVerificationState VerificationState { get; private set; }
    public WorkApprovalState ApprovalState { get; private set; }
    public PrincipalId? ReportedBy { get; private set; }
    /// <summary>How many times work that went quiet was taken over from its holder. Resets when the item is released.</summary>
    public int ReclaimCount { get; private set; }
    /// <summary>
    /// How many times agents took this work and gave it back because they could not do it. A person who offers it again, and an agent
    /// that finishes it, start the count over.
    /// </summary>
    public int GiveBackCount { get; private set; }
    /// <summary>Cancelled work that this one was to wait for, and that a person decided it goes on without.</summary>
    public IReadOnlyList<Guid> GoesOnWithout { get; private set; } = [];
    /// <summary>Which claim is running. One key can be used in two sessions at once, and this tells their jobs apart.</summary>
    public Guid? ClaimId { get; private set; }
    /// <summary>The earliest the holder expects to finish: the lower bound of the estimate it reported when it took the work.</summary>
    public DateTimeOffset? EstimatedFinishFrom { get; private set; }
    /// <summary>The latest the holder expects to finish: its upper bound, and the deadline its claim is judged against.</summary>
    public DateTimeOffset? EstimatedFinishBy { get; private set; }
    public PrincipalId? VerifiedBy { get; private set; }
    public PrincipalId? ApprovedBy { get; private set; }
    public int Version { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public PrincipalId CreatedBy { get; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private WorkItem()
    {
        Id = null!;
        TenantId = null!;
        ProjectId = null!;
        Key = null!;
        Title = null!;
        Description = null!;
        CreatedBy = null!;
    }

    private WorkItem(WorkItemId id, TenantId tenantId, ProjectId projectId, string key,
        string title, string description, MilestoneId? milestoneId, PrincipalId? ownerId,
        DateTimeOffset? dueAt, WorkPriority priority, PrincipalId createdBy, DateTimeOffset now)
    {
        Id = id;
        TenantId = tenantId;
        ProjectId = projectId;
        Key = key;
        Title = title;
        Description = description;
        MilestoneId = milestoneId;
        OwnerId = ownerId;
        DueAt = dueAt;
        Priority = priority;
        PlannedState = PlannedWorkState.Planned;
        ReportedState = ReportedExecutionState.NotStarted;
        VerificationState = WorkVerificationState.Unverified;
        ApprovalState = WorkApprovalState.Pending;
        Version = 1;
        CreatedAt = now;
        CreatedBy = createdBy;
        UpdatedAt = now;
    }

    public static WorkItem Create(TenantId tenantId, ProjectId projectId, string key, string title,
        string description, MilestoneId? milestoneId, PrincipalId? ownerId, DateTimeOffset? dueAt,
        WorkPriority priority, PrincipalId createdBy)
    {
        RequireText(key, nameof(key), 100);
        RequireText(title, nameof(title), 200);
        ArgumentNullException.ThrowIfNull(description);
        if (description.Length > 4000)
            throw new ArgumentException("Description cannot exceed 4000 characters.", nameof(description));
        if (!Enum.IsDefined(priority))
            throw new ArgumentOutOfRangeException(nameof(priority));

        return new WorkItem(WorkItemId.New(), tenantId, projectId, key, title, description,
            milestoneId, ownerId, dueAt, priority, createdBy, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Re-plans the item's details. Execution, verification and approval are untouched: changing what is
    /// planned does not by itself invalidate reported work. Returns null when nothing changed.
    /// </summary>
    public WorkItemTransition? Replan(string title, string description, MilestoneId? milestoneId,
        PrincipalId? ownerId, DateTimeOffset? dueAt, WorkPriority priority, PrincipalId actor,
        string reason, int expectedVersion)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        RequireText(title, nameof(title), 200);
        ArgumentNullException.ThrowIfNull(description);
        if (description.Length > 4000)
            throw new ArgumentException("Description cannot exceed 4000 characters.", nameof(description));
        if (!Enum.IsDefined(priority))
            throw new ArgumentOutOfRangeException(nameof(priority));

        if (Title == title && Description == description && MilestoneId == milestoneId &&
            OwnerId == ownerId && DueAt == dueAt && Priority == priority)
            return null;

        Title = title;
        Description = description;
        MilestoneId = milestoneId;
        OwnerId = ownerId;
        DueAt = dueAt;
        Priority = priority;
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
        return WorkItemTransition.Create(this, WorkItemTransitionDimension.Details, "details", "replanned", actor, reason);
    }

    public WorkItemTransition ChangePlannedState(PlannedWorkState target, PrincipalId actor,
        string reason, int expectedVersion)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        if (!Enum.IsDefined(target) || !IsAllowed(PlannedState, target))
            throw new InvalidOperationException($"Planned state cannot transition from '{PlannedState}' to '{target}'.");

        var previous = PlannedState;
        PlannedState = target;
        return Changed(WorkItemTransitionDimension.Planned, previous, target, actor, reason);
    }

    /// <summary>Takes the work out of the plan. Whoever is building it has to stop, so their claim ends with it.</summary>
    public IReadOnlyList<WorkItemTransition> Cancel(PrincipalId actor, string reason, int expectedVersion)
    {
        var cancelled = ChangePlannedState(PlannedWorkState.Cancelled, actor, reason, expectedVersion);
        return ReportedState == ReportedExecutionState.InProgress ? [cancelled, EndClaim(actor, reason)] : [cancelled];
    }

    /// <summary>
    /// Lets the work start although something it waited for was cancelled. What it was to wait for stays recorded; it only no longer
    /// counts.
    /// </summary>
    public WorkItemTransition GoOnWithout(IReadOnlyCollection<WorkItem> cancelled, PrincipalId actor, string reason, int expectedVersion)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        GoesOnWithout = GoesOnWithout.Concat(cancelled.Select(item => item.Id.Value)).Distinct().ToArray();
        var told = $"Without {string.Join(", ", cancelled.Select(item => item.Key))}. {reason}";
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
        return WorkItemTransition.Create(this, WorkItemTransitionDimension.Details, "waiting", "goes on", actor, told.Length <= 1000 ? told : told[..1000]);
    }

    /// <summary>
    /// An agent speaks for its own work: what another agent has, or reported last, is not its to change, and neither is what a
    /// person has already checked. People can always change it.
    /// </summary>
    public void EnsureAgentMayReport(PrincipalId agent)
    {
        if (ReportedState != ReportedExecutionState.NotStarted && ReportedBy is not null && ReportedBy != agent)
            throw new InvalidOperationException("Another agent has this work or reported it last, so only that agent or a person can report about it.");
        if (ApprovalState == WorkApprovalState.Approved || (VerificationState == WorkVerificationState.Verified && ApprovalState != WorkApprovalState.Rejected))
            throw new InvalidOperationException("A person has already checked this work. Ask a person to send it back if something is wrong with it.");
    }

    public IReadOnlyList<WorkItemTransition> Report(ReportedExecutionState target, PrincipalId actor,
        string reason, int expectedVersion)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        if (PlannedState == PlannedWorkState.Cancelled)
            throw new InvalidOperationException("This work was cancelled, so there is nothing to report about it.");
        if (!Enum.IsDefined(target) || !IsAllowed(ReportedState, target))
            throw new InvalidOperationException($"Reported state cannot transition from '{ReportedState}' to '{target}'.");

        var transitions = new List<WorkItemTransition>();
        var previous = ReportedState;
        ReportedState = target;
        ReportedBy = actor;
        // An estimate belongs to one claim. A plain report never carries one, so it starts without a window.
        EstimatedFinishFrom = null;
        EstimatedFinishBy = null;
        ClaimId = null;
        if (target == ReportedExecutionState.Completed)
            GiveBackCount = 0;
        transitions.Add(Changed(WorkItemTransitionDimension.Reported, previous, target, actor, reason));

        if (target != ReportedExecutionState.Completed)
        {
            if (VerificationState == WorkVerificationState.Verified)
            {
                var oldVerification = VerificationState;
                VerificationState = WorkVerificationState.Unverified;
                VerifiedBy = null;
                transitions.Add(Changed(WorkItemTransitionDimension.Verification,
                    oldVerification, VerificationState, actor, "Execution report changed; verification invalidated."));
            }
            // Reworking the item reopens approval, whether it had been approved or rejected; otherwise a
            // rejected item could never be approved again.
            if (ApprovalState is WorkApprovalState.Approved or WorkApprovalState.Rejected)
            {
                var oldApproval = ApprovalState;
                ApprovalState = WorkApprovalState.Pending;
                ApprovedBy = null;
                transitions.Add(Changed(WorkItemTransitionDimension.Approval,
                    oldApproval, ApprovalState, actor,
                    oldApproval == WorkApprovalState.Rejected
                        ? "Work reopened after rejection; approval is pending again."
                        : "Execution report changed; approval invalidated."));
            }
        }

        return transitions;
    }

    /// <summary>
    /// Takes the work and commits to an estimate: the earliest and latest time the holder expects to finish. The
    /// upper bound is the deadline the claim is judged against, so escalation follows the holder's own promise
    /// instead of a fixed timer.
    /// </summary>
    public IReadOnlyList<WorkItemTransition> StartWork(PrincipalId actor, string reason, int expectedVersion,
        DateTimeOffset finishFrom, DateTimeOffset finishBy)
    {
        EnsureWindow(finishFrom, finishBy);
        var transitions = Report(ReportedExecutionState.InProgress, actor, reason, expectedVersion);
        ClaimId = Guid.NewGuid();
        EstimatedFinishFrom = finishFrom;
        EstimatedFinishBy = finishBy;
        return transitions;
    }

    private static void EnsureWindow(DateTimeOffset from, DateTimeOffset by)
    {
        if (by < from)
            throw new ArgumentException("The latest finish time cannot be before the earliest.");
        if (by <= DateTimeOffset.UtcNow)
            throw new ArgumentException("The latest finish time must be in the future.");
    }

    /// <summary>
    /// Shows the holder is still working: records a progress note and refreshes the item's idle clock, so
    /// work that is merely long is not mistaken for abandoned. Only the agent holding the claim may do this.
    /// </summary>
    public WorkItemTransition Touch(PrincipalId actor, string note, int expectedVersion,
        DateTimeOffset? finishFrom = null, DateTimeOffset? finishBy = null)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(note);
        EnsureNotCancelled();
        if (ReportedState != ReportedExecutionState.InProgress)
            throw new InvalidOperationException("Only work that is in progress can record a heartbeat.");
        if (actor != ReportedBy)
            throw new InvalidOperationException("This work is held by another agent, so only the holder can record progress.");

        // A heartbeat only extends the deadline when the holder says how much longer it needs; a bare note
        // records progress but leaves the promise as it was.
        if (finishBy is { } by)
        {
            // Keep the earlier lower bound unless a new one is given; it can never sit after the new deadline.
            var from = finishFrom ?? EstimatedFinishFrom ?? by;
            if (finishFrom is null && from > by)
                from = by;
            EnsureWindow(from, by);
            EstimatedFinishFrom = from;
            EstimatedFinishBy = by;
        }

        return Changed(WorkItemTransitionDimension.Reported, ReportedState, ReportedState, actor, note);
    }

    /// <summary>
    /// Hands work that went quiet to another agent. The takeover is recorded with the reason and counted, so
    /// repeated takeovers can escalate to a person. The caller decides whether the work is stale; the domain
    /// only requires that it is in progress and held by someone else.
    /// </summary>
    public WorkItemTransition Reclaim(PrincipalId actor, string reason, int expectedVersion,
        DateTimeOffset? finishFrom = null, DateTimeOffset? finishBy = null)
    {
        EnsureVersion(expectedVersion);
        if (finishBy is { } newBy)
            EnsureWindow(finishFrom ?? newBy, newBy);
        EnsureReason(reason);
        EnsureNotCancelled();
        if (ReportedState != ReportedExecutionState.InProgress)
            throw new InvalidOperationException("Only work that is in progress can be taken over.");
        if (actor == ReportedBy)
            throw new InvalidOperationException("The agent already holds this work.");

        ReportedBy = actor;
        ClaimId = Guid.NewGuid();
        ReclaimCount++;
        EstimatedFinishFrom = finishBy is { } ? finishFrom ?? finishBy : null;
        EstimatedFinishBy = finishBy;
        return Changed(WorkItemTransitionDimension.Reported, ReportedState, ReportedState, actor, reason);
    }

    /// <summary>
    /// Gives work back to the pool so any agent can claim it. The holder can release its own claim; a person with
    /// review authority can release anyone's (<paramref name="mayReleaseAny"/>). Execution is back to NotStarted
    /// and the reclaim count starts over. <paramref name="cannotDo"/> says that the agent could not do the work, which counts
    /// against the work; an agent that only stops says nothing about it. Work that agents gave back too often is offered to them
    /// again when a person releases it.
    /// </summary>
    public WorkItemTransition Release(PrincipalId actor, string reason, int expectedVersion, bool mayReleaseAny, bool cannotDo = false)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        if (mayReleaseAny && ReportedState == ReportedExecutionState.NotStarted && GiveBackCount > 0)
        {
            GiveBackCount = 0;
            return Changed(WorkItemTransitionDimension.Reported, ReportedState, ReportedState, actor, reason);
        }
        if (ReportedState != ReportedExecutionState.InProgress)
            throw new InvalidOperationException("Only work that is in progress can be released.");
        if (!mayReleaseAny && actor != ReportedBy)
            throw new InvalidOperationException("Only the agent holding this work, or a person with review authority, can release it.");

        GiveBackCount = mayReleaseAny ? 0 : cannotDo ? GiveBackCount + 1 : GiveBackCount;
        return EndClaim(actor, reason);
    }

    private WorkItemTransition EndClaim(PrincipalId actor, string reason)
    {
        var previous = ReportedState;
        ReportedState = ReportedExecutionState.NotStarted;
        ReportedBy = null;
        ClaimId = null;
        ReclaimCount = 0;
        EstimatedFinishFrom = null;
        EstimatedFinishBy = null;
        return Changed(WorkItemTransitionDimension.Reported, previous, ReportedState, actor, reason);
    }

    /// <summary>
    /// Returns work that was reported finished, stuck or failed to the pool. Reopening it and letting it go belong together:
    /// the reviewer who sends it back is not the one who builds it.
    /// </summary>
    public IReadOnlyList<WorkItemTransition> SendBack(PrincipalId actor, string reason, int expectedVersion)
    {
        if (ReportedState is ReportedExecutionState.NotStarted or ReportedExecutionState.InProgress)
            throw new InvalidOperationException("Only work that was reported finished, stuck or failed can be sent back.");
        var reopened = Report(ReportedExecutionState.InProgress, actor, reason, expectedVersion);
        return [.. reopened, Release(actor, reason, Version, mayReleaseAny: true)];
    }

    public WorkItemTransition Verify(PrincipalId actor, string reason, int expectedVersion)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        if (ReportedState != ReportedExecutionState.Completed)
            throw new InvalidOperationException("Work item must be reported completed before verification.");
        if (VerificationState == WorkVerificationState.Verified)
            throw new InvalidOperationException("Work item is already verified.");
        if (actor == ReportedBy)
            throw new InvalidOperationException("Whoever reported the work as completed cannot also verify it.");

        var previous = VerificationState;
        VerificationState = WorkVerificationState.Verified;
        VerifiedBy = actor;
        return Changed(WorkItemTransitionDimension.Verification, previous, VerificationState, actor, reason);
    }

    /// <param name="verifierMayApprove">The project allows whoever checked the work to approve it too. Whoever built it never may.</param>
    public WorkItemTransition Approve(PrincipalId actor, string reason, int expectedVersion, bool verifierMayApprove = false)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        if (VerificationState != WorkVerificationState.Verified)
            throw new InvalidOperationException("Work item must be verified before approval.");
        if (actor == ReportedBy)
            throw new InvalidOperationException("Whoever built the work cannot approve it.");
        if (actor == VerifiedBy && !verifierMayApprove)
            throw new InvalidOperationException(
                "Whoever checked the work cannot approve it as well. An Owner can allow that in the project's settings.");
        if (ApprovalState != WorkApprovalState.Pending)
            throw new InvalidOperationException($"Work item approval cannot transition from '{ApprovalState}' to Approved.");

        var previous = ApprovalState;
        ApprovalState = WorkApprovalState.Approved;
        ApprovedBy = actor;
        return Changed(WorkItemTransitionDimension.Approval, previous, ApprovalState, actor, reason);
    }

    public WorkItemTransition RejectApproval(PrincipalId actor, string reason, int expectedVersion)
    {
        EnsureVersion(expectedVersion);
        EnsureReason(reason);
        if (VerificationState != WorkVerificationState.Verified)
            throw new InvalidOperationException("Work item must be verified before approval can be rejected.");
        if (ApprovalState != WorkApprovalState.Pending)
            throw new InvalidOperationException($"Work item approval cannot transition from '{ApprovalState}' to Rejected.");

        var previous = ApprovalState;
        ApprovalState = WorkApprovalState.Rejected;
        ApprovedBy = actor;
        return Changed(WorkItemTransitionDimension.Approval, previous, ApprovalState, actor, reason);
    }

    private WorkItemTransition Changed<T>(WorkItemTransitionDimension dimension, T from, T to,
        PrincipalId actor, string reason) where T : struct, Enum
    {
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
        return WorkItemTransition.Create(this, dimension, from.ToString(), to.ToString(), actor, reason);
    }

    private void EnsureNotCancelled()
    {
        if (PlannedState == PlannedWorkState.Cancelled)
            throw new InvalidOperationException("This work was cancelled. Stop working on it.");
    }

    private void EnsureVersion(int expectedVersion)
    {
        if (expectedVersion != Version)
            throw new WorkItemConcurrencyException(expectedVersion, Version);
    }

    private static bool IsAllowed(PlannedWorkState from, PlannedWorkState to) =>
        (from, to) switch
        {
            (PlannedWorkState.Planned, PlannedWorkState.Ready or PlannedWorkState.Cancelled) => true,
            (PlannedWorkState.Ready, PlannedWorkState.Planned or PlannedWorkState.InProgress or PlannedWorkState.Cancelled) => true,
            // Re-planning: cancelled work can be brought back into the plan.
            (PlannedWorkState.Cancelled, PlannedWorkState.Planned) => true,
            (PlannedWorkState.InProgress, PlannedWorkState.Blocked or PlannedWorkState.Cancelled) => true,
            (PlannedWorkState.Blocked, PlannedWorkState.InProgress or PlannedWorkState.Cancelled) => true,
            _ => false,
        };

    private static bool IsAllowed(ReportedExecutionState from, ReportedExecutionState to) =>
        (from, to) switch
        {
            (ReportedExecutionState.NotStarted, ReportedExecutionState.InProgress or ReportedExecutionState.Blocked or ReportedExecutionState.Completed or ReportedExecutionState.Failed) => true,
            (ReportedExecutionState.InProgress, ReportedExecutionState.Blocked or ReportedExecutionState.Completed or ReportedExecutionState.Failed) => true,
            (ReportedExecutionState.Blocked, ReportedExecutionState.InProgress or ReportedExecutionState.Completed or ReportedExecutionState.Failed) => true,
            (ReportedExecutionState.Completed, ReportedExecutionState.InProgress) => true,
            (ReportedExecutionState.Failed, ReportedExecutionState.InProgress) => true,
            _ => false,
        };

    private static void EnsureReason(string reason) => RequireText(reason, nameof(reason), 1000);

    private static void RequireText(string value, string parameter, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{parameter} is required.", parameter);
        if (value.Length > maxLength)
            throw new ArgumentException($"{parameter} cannot exceed {maxLength} characters.", parameter);
    }
}
