using System.Text.Json;

namespace DevWeave.AgentClient;

/// <summary>What the executor decided about the work it was given.</summary>
public enum WorkResult
{
    /// <summary>Done: report it Completed. A person still verifies and approves.</summary>
    Completed,
    /// <summary>Tried and could not do it: report it Failed so a person sees why.</summary>
    Failed,
    /// <summary>Cannot or will not do it: give it back so any agent can take it.</summary>
    GiveBack,
}

public sealed record WorkOutcome(WorkResult Result, string Reason)
{
    public static WorkOutcome Completed(string reason) => new(WorkResult.Completed, reason);
    public static WorkOutcome Failed(string reason) => new(WorkResult.Failed, reason);
    public static WorkOutcome GiveBack(string reason) => new(WorkResult.GiveBack, reason);
}

/// <summary>A work item this agent holds, as the control plane described it when it was claimed.</summary>
public sealed record ClaimedWork(
    Guid Id,
    string Key,
    string Title,
    string Description,
    IReadOnlyList<Guid> DependsOn,
    bool Reclaimed,
    JsonElement Raw)
{
    /// <summary>Which claim this is. It keeps two workers that share a key out of each other's jobs.</summary>
    public Guid? ClaimId => Raw.TryGetProperty("claimId", out var claim) && claim.ValueKind == JsonValueKind.String ? claim.GetGuid() : null;

    /// <summary>
    /// What the design says about this work: warnings, then sections from what to build to why it exists. Give it to whatever
    /// does the work. Null only from a DevWeave that does not send it yet.
    /// </summary>
    public JsonElement? Bundle => Raw.TryGetProperty("bundle", out var bundle) ? bundle : null;
}

/// <summary>
/// Lets the executor talk to the heartbeat while it works: the note sent with the next heartbeat, and a request for
/// more time. Asking for time moves the deadline the control plane judges the claim against; staying silent keeps it.
/// </summary>
public sealed class WorkProgress
{
    private int _moreMinutes;

    /// <summary>What has been done so far; sent with every heartbeat.</summary>
    public volatile string Note = "Working.";

    /// <summary>Promise to finish within this many more minutes, counted from the next heartbeat.</summary>
    public void RequestMoreTime(int remainingMaxMinutes) => Interlocked.Exchange(ref _moreMinutes, Math.Max(1, remainingMaxMinutes));

    internal int TakeRequestedMinutes() => Interlocked.Exchange(ref _moreMinutes, 0);

    /// <summary>The heartbeat that carried the request did not arrive, so the next one has to, unless the agent asked again.</summary>
    internal void KeepRequestedMinutes(int minutes) => Interlocked.CompareExchange(ref _moreMinutes, minutes, 0);
}

/// <summary>The part an agent host supplies: do the work. The token is cancelled if the claim is lost or the host stops.</summary>
public interface IWorkExecutor
{
    Task<WorkOutcome> ExecuteAsync(ClaimedWork work, WorkProgress progress, CancellationToken ct);
}

public sealed record WorkerOptions
{
    /// <summary>The fewest minutes a piece of work usually takes this agent. Reported at claim time.</summary>
    public int EstimateMinMinutes { get; init; } = 5;
    /// <summary>The most minutes it should take. This is the deadline: overrun it and the control plane escalates.</summary>
    public int EstimateMaxMinutes { get; init; } = 60;
    /// <summary>How often to tell the control plane the claim is alive. Keep it well under the upper bound.</summary>
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromMinutes(2);
    public string? MilestoneKey { get; init; }
    /// <summary>Low, Normal, High or Critical: take only work at this priority or higher.</summary>
    public string? MinPriority { get; init; }
}

public enum RunStatus
{
    /// <summary>Nothing was ready; ask again later.</summary>
    NothingReady,
    Completed,
    Failed,
    /// <summary>Given back to the pool: the executor asked, threw, or the host stopped.</summary>
    GivenBack,
    /// <summary>The claim was taken over while working. The work was abandoned and nothing was reported.</summary>
    ClaimLost,
}

public sealed record RunResult(RunStatus Status, ClaimedWork? Work, string Detail);

/// <summary>
/// The agent side of "pick independent work off the dependency graph": claim the next ready item, keep the claim alive
/// while working, and always end by reporting or releasing it, so work is never left held by an agent that stopped.
/// </summary>
public sealed class WorkerLoop(DevWeaveMcpClient client, IWorkExecutor executor, WorkerOptions? options = null)
{
    private readonly WorkerOptions _options = options ?? new WorkerOptions();

    /// <summary>Takes work until nothing is ready, <paramref name="maxItems"/> is reached or the host stops.</summary>
    public async Task<IReadOnlyList<RunResult>> RunUntilIdleAsync(int maxItems = int.MaxValue, CancellationToken ct = default)
    {
        var results = new List<RunResult>();
        while (results.Count < maxItems && !ct.IsCancellationRequested)
        {
            var result = await RunOnceAsync(ct);
            if (result.Status == RunStatus.NothingReady)
                break;
            results.Add(result);
            if (result.Status == RunStatus.GivenBack)
                break; // Handing the same item straight back to ourselves would loop; let another agent or a later run take it.
        }
        return results;
    }

    public async Task<RunResult> RunOnceAsync(CancellationToken ct = default)
    {
        var arguments = new Dictionary<string, object>
        {
            ["estimateMinMinutes"] = _options.EstimateMinMinutes,
            ["estimateMaxMinutes"] = _options.EstimateMaxMinutes,
        };
        if (!string.IsNullOrWhiteSpace(_options.MilestoneKey)) arguments["milestoneKey"] = _options.MilestoneKey;
        if (!string.IsNullOrWhiteSpace(_options.MinPriority)) arguments["minPriority"] = _options.MinPriority;
        var claim = await client.CallToolAsync("claim_next_ready_work_item", arguments, ct);

        if (!claim.GetProperty("claimed").GetBoolean())
            return new RunResult(RunStatus.NothingReady, null, claim.TryGetProperty("hint", out var hint) ? hint.GetString() ?? "" : "");

        var work = ReadWork(claim);

        // The executor runs under its own token: cancelled when the host stops or the claim turns out to be lost.
        using var working = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var progress = new WorkProgress();
        var claimLost = false;
        var heartbeat = HeartbeatAsync(work, progress, working, () => claimLost = true);

        WorkOutcome outcome;
        try
        {
            outcome = await executor.ExecuteAsync(work, progress, working.Token);
        }
        catch (OperationCanceledException) when (claimLost)
        {
            await StopHeartbeatAsync(working, heartbeat);
            return new RunResult(RunStatus.ClaimLost, work, "The claim was taken over; the work was abandoned.");
        }
        catch (OperationCanceledException)
        {
            await StopHeartbeatAsync(working, heartbeat);
            await ReleaseAsync(work, "The agent is stopping.", stopping: true);
            return new RunResult(RunStatus.GivenBack, work, "The agent was stopped; the work was given back.");
        }
        catch (Exception ex)
        {
            await StopHeartbeatAsync(working, heartbeat);
            await ReleaseAsync(work, $"The agent hit an error: {ex.GetType().Name}: {ex.Message}");
            return new RunResult(RunStatus.GivenBack, work, $"The executor threw {ex.GetType().Name}; the work was given back.");
        }

        await StopHeartbeatAsync(working, heartbeat);
        if (claimLost)
            return new RunResult(RunStatus.ClaimLost, work, "The claim was taken over; nothing was reported.");

        switch (outcome.Result)
        {
            case WorkResult.Completed:
                await ReportAsync(work, "Completed", outcome.Reason);
                return new RunResult(RunStatus.Completed, work, outcome.Reason);
            case WorkResult.Failed:
                await ReportAsync(work, "Failed", outcome.Reason);
                return new RunResult(RunStatus.Failed, work, outcome.Reason);
            default:
                await ReleaseAsync(work, outcome.Reason);
                return new RunResult(RunStatus.GivenBack, work, outcome.Reason);
        }
    }

    private Task HeartbeatAsync(ClaimedWork work, WorkProgress progress, CancellationTokenSource working, Action onLost) =>
        Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(_options.HeartbeatInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(working.Token))
                {
                    var more = progress.TakeRequestedMinutes();
                    try
                    {
                        await client.CallToolAsync("heartbeat_work_item", more > 0
                            ? new { workItemId = work.Id, claimId = work.ClaimId, note = progress.Note, remainingMinMinutes = 0, remainingMaxMinutes = more }
                            : (object)new { workItemId = work.Id, claimId = work.ClaimId, note = progress.Note }, working.Token);
                    }
                    catch (DevWeaveMcpException ex) when (ex.IsConflict)
                    {
                        // Someone else holds it now: stop working on it, and do not report or release what is not ours.
                        onLost();
                        await working.CancelAsync();
                        return;
                    }
                    catch (HttpRequestException)
                    {
                        // A missed heartbeat is survivable; the next tick tries again before the deadline passes.
                        progress.KeepRequestedMinutes(more);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        });

    private static async Task StopHeartbeatAsync(CancellationTokenSource working, Task heartbeat)
    {
        await working.CancelAsync();
        await heartbeat;
    }

    private Task ReportAsync(ClaimedWork work, string state, string reason) =>
        client.CallToolAsync("report_work_item", new { workItemId = work.Id, claimId = work.ClaimId, state, reason }, CancellationToken.None);

    private Task ReleaseAsync(ClaimedWork work, string reason, bool stopping = false) =>
        client.CallToolAsync("release_work_item", new { workItemId = work.Id, claimId = work.ClaimId, reason, stopping }, CancellationToken.None);

    private static ClaimedWork ReadWork(JsonElement claim)
    {
        var item = claim.GetProperty("workItem");
        return new ClaimedWork(
            item.GetProperty("id").GetGuid(),
            item.GetProperty("key").GetString() ?? "",
            item.GetProperty("title").GetString() ?? "",
            item.TryGetProperty("description", out var description) ? description.GetString() ?? "" : "",
            item.TryGetProperty("dependsOn", out var depends)
                ? depends.EnumerateArray().Select(d => d.GetGuid()).ToArray()
                : [],
            claim.TryGetProperty("reclaimed", out var reclaimed) && reclaimed.GetBoolean(),
            claim.Clone());
    }
}
