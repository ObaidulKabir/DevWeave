using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Lifecycle;

/// <summary>Optional narrowing of which ready work an agent is willing to take.</summary>
public sealed record ReadyWorkFilter(MilestoneId? MilestoneId, string? MilestoneKey, WorkPriority? MinPriority);

/// <summary>
/// What an agent promises when it takes work: how long it expects the work to take, at best and at worst. The
/// upper bound is its deadline; escalation follows from it.
/// </summary>
public sealed record ClaimEstimate(TimeSpan Min, TimeSpan Max);

/// <summary>A work item named briefly: enough for an agent to see what it depends on or unblocks.</summary>
public sealed record WorkItemRef(Guid Id, string Key, string Title, ReportedExecutionState ReportedState);

/// <summary>Why nothing was claimed: no ready work exists, or outside writers kept changing every candidate.</summary>
public enum NothingClaimedReason
{
    NoReadyWork,
    Contended,
}

/// <summary>
/// Outcome of <see cref="ClaimNextReadyWorkItem"/>. When Claimed, Change holds the item with its new state; when it
/// was taken over from another agent, Reclaimed is true and PreviousHolder says from whom. Otherwise Reason says
/// why nothing was claimed. NeedsAttention lists work a person has to decide about: it went quiet beyond what agents may take
/// over, agents gave it back too often, or it waits for work that was cancelled.
/// </summary>
public sealed record ReadyWorkClaim(
    bool Claimed,
    WorkItemChange? Change,
    IReadOnlyList<WorkItemRef> DependsOn,
    IReadOnlyList<WorkItemRef> Dependents,
    int RemainingReady,
    IReadOnlyList<string> AlreadyHeld,
    NothingClaimedReason? Reason,
    int WaitingOnDependencies,
    int InProgress,
    int Completed,
    bool Reclaimed,
    Guid? PreviousHolder,
    IReadOnlyList<string> NeedsAttention);

/// <summary>
/// Picks the next piece of work an agent can start and claims it exclusively, in one call. The control plane
/// already holds the dependency graph and the version counter, so the agent does not re-derive them or retry
/// on collisions. Work is ready when it is Planned or Ready, NotStarted, and every dependency is reported
/// Completed. Claims on a project queue behind a per-project lock, so no two agents are handed the same item.
///
/// Claims never last forever (see <see cref="WorkClaimPolicy"/>): work that has gone quiet past the stale
/// threshold is taken over before any fresh work, because it is the oldest unfinished work and usually blocks
/// something. Work that is quiet beyond what agents may take over, or that keeps going quiet, is not claimed:
/// it is reported in NeedsAttention for a person to release or reassign.
/// </summary>
public sealed class ClaimNextReadyWorkItem(
    ListWorkItems list,
    ListMilestones milestones,
    TransitionWorkItem transition,
    IWorkClaimGate gate,
    IConflictRecovery recovery,
    WorkClaimPolicy policy)
{
    // Claims queue up behind a per-project lock, so they do not race each other. This retry only covers a writer
    // outside the claim path (a person or another tool) changing the same item between the read and the write.
    private const int MaxAttempts = 3;

    public async Task<ReadyWorkClaim> ExecuteAsync(
        TenantId tenantId,
        ProjectId projectId,
        PrincipalId actorId,
        ReadyWorkFilter filter,
        ClaimEstimate estimate,
        CancellationToken ct = default)
    {
        if (estimate.Min < TimeSpan.Zero || estimate.Max <= TimeSpan.Zero)
            throw new ArgumentException("Estimates must be positive numbers of minutes.");
        if (estimate.Max < estimate.Min)
            throw new ArgumentException("The upper bound estimate cannot be shorter than the lower bound.");
        if (estimate.Max > policy.MaxEstimate)
            throw new ArgumentException(
                $"The upper bound estimate cannot exceed {(int)policy.MaxEstimate.TotalMinutes} minutes. Claim smaller work, or send a new estimate with heartbeat_work_item as it goes.");

        var milestone = filter.MilestoneId;
        if (milestone is null && !string.IsNullOrWhiteSpace(filter.MilestoneKey))
        {
            var all = await milestones.ExecuteAsync(tenantId, projectId, actorId, ct);
            milestone = all.FirstOrDefault(m => string.Equals(m.Key, filter.MilestoneKey, StringComparison.OrdinalIgnoreCase))?.Id
                ?? throw new NotFoundException($"Milestone '{filter.MilestoneKey}' was not found in this project.");
        }

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            try
            {
                return await gate.RunAsync(projectId, innerCt =>
                    ClaimOnceAsync(tenantId, projectId, actorId, milestone, filter.MinPriority, estimate, innerCt), ct);
            }
            catch (Exception ex) when (ex is ConflictException or WorkItemConcurrencyException)
            {
                // Someone outside the claim path changed the candidate first. Drop the failed write and look again.
                recovery.DiscardPendingChanges();
            }
        }

        // Only reachable under sustained outside writes to the candidates; the caller can simply ask again.
        var snapshot = Analyze(await list.ExecuteAsync(tenantId, projectId, actorId, ct), milestone, filter.MinPriority, actorId);
        return Nothing(snapshot, NothingClaimedReason.Contended);
    }

    private async Task<ReadyWorkClaim> ClaimOnceAsync(
        TenantId tenantId,
        ProjectId projectId,
        PrincipalId actorId,
        MilestoneId? milestone,
        WorkPriority? minPriority,
        ClaimEstimate estimate,
        CancellationToken ct)
    {
        var items = await list.ExecuteAsync(tenantId, projectId, actorId, ct);
        var analysis = Analyze(items, milestone, minPriority, actorId);
        if (analysis.Candidates.Count == 0)
            return Nothing(analysis, NothingClaimedReason.NoReadyWork);

        var candidate = analysis.Candidates[0];
        var byId = items.ToDictionary(i => i.Item.Id);
        var previousHolder = candidate.Reclaim ? candidate.Details.Item.ReportedBy?.Value : null;

        var now = DateTimeOffset.UtcNow;
        var finishFrom = now + estimate.Min;
        var finishBy = now + estimate.Max;
        var window = $"Estimated {(int)estimate.Min.TotalMinutes}-{(int)estimate.Max.TotalMinutes} minutes.";

        var change = candidate.Reclaim
            ? await transition.ReclaimAsync(
                tenantId, projectId, candidate.Details.Item.Id, actorId,
                $"Taken over {FormatOverdue(candidate.Overdue)} (previous holder {previousHolder}); " +
                $"takeover {candidate.Details.Item.ReclaimCount + 1}. {window}",
                candidate.Details.Item.Version, finishFrom, finishBy, ct)
            : await transition.StartWorkAsync(
                tenantId, projectId, candidate.Details.Item.Id, actorId,
                $"Claimed through claim_next_ready_work_item. {window}",
                candidate.Details.Item.Version, finishFrom, finishBy, ct);

        return new ReadyWorkClaim(
            Claimed: true,
            Change: change,
            DependsOn: candidate.Details.DependsOn.Where(byId.ContainsKey).Select(id => Ref(byId[id].Item)).ToArray(),
            Dependents: items.Where(i => i.DependsOn.Contains(candidate.Details.Item.Id)).Select(i => Ref(i.Item)).ToArray(),
            RemainingReady: analysis.Candidates.Count - 1,
            AlreadyHeld: analysis.AlreadyHeld,
            Reason: null,
            WaitingOnDependencies: analysis.WaitingOnDependencies,
            InProgress: analysis.InProgress + (candidate.Reclaim ? 0 : 1),
            Completed: analysis.Completed,
            Reclaimed: candidate.Reclaim,
            PreviousHolder: previousHolder,
            NeedsAttention: analysis.NeedsAttention);
    }

    private Analysis Analyze(
        IReadOnlyList<WorkItemDetails> items,
        MilestoneId? milestone,
        WorkPriority? minPriority,
        PrincipalId actorId)
    {
        var now = DateTimeOffset.UtcNow;
        var byId = items.ToDictionary(i => i.Item.Id, i => i.Item);
        var ready = new List<Candidate>();
        var stale = new List<Candidate>();
        var needsAttention = new List<string>();
        var waiting = 0;

        foreach (var details in items)
        {
            var item = details.Item;
            var claim = WorkClaims.Describe(item, policy, now);

            // Quiet work beyond what agents may take over is reported whatever the filters are: it needs a person.
            if (claim.State == WorkClaimState.NeedsAttention)
            {
                needsAttention.Add(item.Key);
                continue;
            }

            if (milestone is not null && item.MilestoneId != milestone)
                continue;
            if (minPriority is not null && item.Priority < minPriority)
                continue;

            if (claim.State == WorkClaimState.Stale)
            {
                // Taking over your own quiet work is not a takeover; the holder should just keep going.
                if (item.ReportedBy != actorId)
                    stale.Add(new Candidate(details, Reclaim: true, claim.OverdueBy ?? claim.Idle ?? TimeSpan.Zero));
                continue;
            }

            if (item.ReportedState != ReportedExecutionState.NotStarted ||
                item.PlannedState is not (PlannedWorkState.Planned or PlannedWorkState.Ready))
                continue;

            var waitsFor = details.DependsOn.Where(id => !item.GoesOnWithout.Contains(id.Value)).ToArray();
            var dependenciesDone = waitsFor.All(id =>
                byId.TryGetValue(id, out var below) && below.ReportedState == ReportedExecutionState.Completed);
            if (dependenciesDone)
                ready.Add(new Candidate(details, Reclaim: false, TimeSpan.Zero));
            else if (waitsFor.Any(id => byId.TryGetValue(id, out var below) && WorkClaims.WillNeverFinish(below)))
                needsAttention.Add(item.Key);
            else
                waiting++;
        }

        // Rescue the longest-quiet work first. Fresh work goes highest priority first, then the earliest due
        // date, then the oldest item, then key: a stable order so agents asking together see the same sequence.
        var candidates = stale
            .OrderByDescending(c => c.Overdue)
            .ThenByDescending(c => c.Details.Item.Priority)
            .ThenBy(c => c.Details.Item.Key, StringComparer.Ordinal)
            .Concat(ready
                .OrderByDescending(c => c.Details.Item.Priority)
                .ThenBy(c => c.Details.Item.DueAt ?? DateTimeOffset.MaxValue)
                .ThenBy(c => c.Details.Item.CreatedAt)
                .ThenBy(c => c.Details.Item.Key, StringComparer.Ordinal))
            .ToList();

        return new Analysis(
            candidates,
            waiting,
            items.Count(i => i.Item.ReportedState == ReportedExecutionState.InProgress),
            items.Count(i => i.Item.ReportedState == ReportedExecutionState.Completed),
            items.Where(i => i.Item.ReportedState == ReportedExecutionState.InProgress && i.Item.ReportedBy == actorId)
                .Select(i => i.Item.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray(),
            needsAttention.OrderBy(k => k, StringComparer.Ordinal).ToArray());
    }

    private static ReadyWorkClaim Nothing(Analysis analysis, NothingClaimedReason reason) =>
        new(false, null, [], [], analysis.Candidates.Count, analysis.AlreadyHeld, reason,
            analysis.WaitingOnDependencies, analysis.InProgress, analysis.Completed,
            Reclaimed: false, PreviousHolder: null, NeedsAttention: analysis.NeedsAttention);

    private static WorkItemRef Ref(WorkItem item) => new(item.Id.Value, item.Key, item.Title, item.ReportedState);

    private static string FormatOverdue(TimeSpan overdue) =>
        $"after going {(int)Math.Round(overdue.TotalMinutes)} minutes past its estimated finish";

    private sealed record Candidate(WorkItemDetails Details, bool Reclaim, TimeSpan Overdue);

    private sealed record Analysis(
        IReadOnlyList<Candidate> Candidates,
        int WaitingOnDependencies,
        int InProgress,
        int Completed,
        IReadOnlyList<string> AlreadyHeld,
        IReadOnlyList<string> NeedsAttention);
}
