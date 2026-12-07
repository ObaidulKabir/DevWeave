using DevWeave.Domain.Lifecycle;

namespace DevWeave.Application.Lifecycle;

/// <summary>
/// When claimed work counts as abandoned, and what happens next. An agent may stop working for many reasons
/// (crash, lost connection, wrong task, no capacity), so a claim is never owned forever. When an agent takes
/// work it commits to an estimate: the earliest and latest time it expects to finish. The latest time is its
/// deadline, and escalation follows from it:
/// <list type="number">
/// <item>Held: before the deadline. Nobody else touches it.</item>
/// <item>Overdue: past the deadline by less than <see cref="OverdueGrace"/>. An early warning; the holder can
/// still finish or send a new estimate.</item>
/// <item>Stale: past the deadline by <see cref="OverdueGrace"/>. Another agent asking for work takes it over
/// automatically, and the takeover is recorded and counted.</item>
/// <item>Needs attention: past the deadline by <see cref="EscalateGrace"/>, or stale after already being taken over
/// <see cref="MaxReclaims"/> times. Agents no longer take it; a person decides, and can release it to the pool.</item>
/// </list>
/// Work claimed without an estimate (for example reported in progress by a plain report) has no deadline, so it
/// falls back to idle time: stale after <see cref="StaleAfter"/> without progress, needs attention after
/// <see cref="EscalateAfter"/>. The holder keeps a claim alive with heartbeat_work_item, can extend its deadline
/// by sending a new estimate, and can give the work up with release_work_item. Work that agents gave back <see cref="MaxGiveBacks"/>
/// times because they could not do it needs attention as well: the next agent would not do better.
/// </summary>
public sealed record WorkClaimPolicy
{
    public WorkClaimPolicy(
        TimeSpan staleAfter,
        TimeSpan escalateAfter,
        int maxReclaims,
        TimeSpan? overdueGrace = null,
        TimeSpan? escalateGrace = null,
        TimeSpan? maxEstimate = null,
        int maxGiveBacks = 3)
    {
        if (staleAfter <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(staleAfter), "StaleAfter must be positive.");
        if (escalateAfter < staleAfter)
            throw new ArgumentOutOfRangeException(nameof(escalateAfter), "EscalateAfter cannot be shorter than StaleAfter.");
        if (maxReclaims < 0)
            throw new ArgumentOutOfRangeException(nameof(maxReclaims), "MaxReclaims cannot be negative.");
        if (maxGiveBacks < 1)
            throw new ArgumentOutOfRangeException(nameof(maxGiveBacks), "MaxGiveBacks must be positive.");

        var overdue = overdueGrace ?? TimeSpan.FromMinutes(15);
        var escalate = escalateGrace ?? TimeSpan.FromMinutes(60);
        var cap = maxEstimate ?? TimeSpan.FromHours(8);
        if (overdue <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(overdueGrace), "OverdueGrace must be positive.");
        if (escalate < overdue)
            throw new ArgumentOutOfRangeException(nameof(escalateGrace), "EscalateGrace cannot be shorter than OverdueGrace.");
        if (cap <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maxEstimate), "MaxEstimate must be positive.");

        StaleAfter = staleAfter;
        EscalateAfter = escalateAfter;
        MaxReclaims = maxReclaims;
        MaxGiveBacks = maxGiveBacks;
        OverdueGrace = overdue;
        EscalateGrace = escalate;
        MaxEstimate = cap;
    }

    /// <summary>Without an estimate: idle time after which work is stale.</summary>
    public TimeSpan StaleAfter { get; }

    /// <summary>Without an estimate: idle time after which work needs a person.</summary>
    public TimeSpan EscalateAfter { get; }

    /// <summary>Takeovers allowed before stale work goes to a person instead.</summary>
    public int MaxReclaims { get; }

    /// <summary>How often agents may give work back before it goes to a person instead.</summary>
    public int MaxGiveBacks { get; }

    /// <summary>How far past its own deadline a claim may run before another agent can take it over.</summary>
    public TimeSpan OverdueGrace { get; }

    /// <summary>How far past its deadline before agents stop taking it and a person must decide.</summary>
    public TimeSpan EscalateGrace { get; }

    /// <summary>The longest an agent may promise at once, so an estimate cannot be used to hold work indefinitely.</summary>
    public TimeSpan MaxEstimate { get; }

    public static WorkClaimPolicy Default { get; } = new(TimeSpan.FromMinutes(60), TimeSpan.FromHours(4), 2);
}

/// <summary>Where a piece of work stands in the claim lifecycle. None means nobody is working on it.</summary>
public enum WorkClaimState
{
    None,
    Held,
    Overdue,
    Stale,
    NeedsAttention,
}

/// <summary>
/// The claim on one work item, derived from its state, its estimate and the clock; nothing extra is stored.
/// FinishFrom and FinishBy are the holder's reported window, when it gave one.
/// </summary>
public sealed record WorkClaimStatus(
    WorkClaimState State,
    Guid? HolderId,
    TimeSpan? Idle,
    TimeSpan? OverdueBy,
    DateTimeOffset? FinishFrom,
    DateTimeOffset? FinishBy,
    int ReclaimCount,
    int GiveBackCount);

public static class WorkClaims
{
    /// <summary>Whatever waits for this waits for ever, until a person decides that it can go on without it.</summary>
    public static bool WillNeverFinish(WorkItem item) =>
        item.PlannedState == PlannedWorkState.Cancelled && item.ReportedState != ReportedExecutionState.Completed;

    public static WorkClaimStatus Describe(WorkItem item, WorkClaimPolicy policy, DateTimeOffset now)
    {
        // Nobody is waited for, and nobody is asked, where the work is no longer wanted.
        if (item.PlannedState == PlannedWorkState.Cancelled)
            return Nobody(WorkClaimState.None);
        if (item.ReportedState != ReportedExecutionState.InProgress)
            return Nobody(item.ReportedState == ReportedExecutionState.NotStarted && item.GiveBackCount >= policy.MaxGiveBacks
                ? WorkClaimState.NeedsAttention : WorkClaimState.None);
        WorkClaimStatus Nobody(WorkClaimState state) => new(state, null, null, null, null, null, item.ReclaimCount, item.GiveBackCount);

        var idle = Max(now - item.UpdatedAt, TimeSpan.Zero);
        var holder = item.ReportedBy?.Value;

        if (item.EstimatedFinishBy is { } by)
        {
            var overdue = now - by;
            var state = overdue < TimeSpan.Zero
                ? WorkClaimState.Held
                : overdue >= policy.EscalateGrace || (overdue >= policy.OverdueGrace && item.ReclaimCount >= policy.MaxReclaims)
                    ? WorkClaimState.NeedsAttention
                    : overdue >= policy.OverdueGrace
                        ? WorkClaimState.Stale
                        : WorkClaimState.Overdue;
            return new WorkClaimStatus(state, holder, idle, overdue > TimeSpan.Zero ? overdue : null,
                item.EstimatedFinishFrom, by, item.ReclaimCount, item.GiveBackCount);
        }

        var fallback = idle >= policy.EscalateAfter || (idle >= policy.StaleAfter && item.ReclaimCount >= policy.MaxReclaims)
            ? WorkClaimState.NeedsAttention
            : idle >= policy.StaleAfter
                ? WorkClaimState.Stale
                : WorkClaimState.Held;
        return new WorkClaimStatus(fallback, holder, idle, null, null, null, item.ReclaimCount, item.GiveBackCount);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
