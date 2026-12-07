using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Lifecycle;

/// <summary>
/// What happened around a piece of work that whoever builds it has to know: why it is no longer theirs, and whether the work it
/// builds on still stands. Agents do not look at a screen, so they are told in the answer to whatever they do next.
/// </summary>
public sealed class WorkNews(IWorkPlanningRepository work, IPrincipalRepository principals)
{
    /// <summary>Why an agent that thinks it has the work does not have it, or null when nothing in the history says so.</summary>
    public async Task<string?> WhyLostAsync(TenantId tenantId, ProjectId projectId, WorkItem item, PrincipalId agent, CancellationToken ct = default)
    {
        var events = WorkHistory.Tell(await work.ListTransitionsAsync(tenantId, projectId, item.Id, ct));
        var mine = -1;
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Actor == agent && events[i].Kind is WorkEventKind.Started or WorkEventKind.TakenOver or WorkEventKind.Progress)
                mine = i;
        }
        // What the agent itself reported is no news to it.
        if (mine < 0 || events.Skip(mine + 1).LastOrDefault(entry => Ends(entry) && !(entry.Actor == agent && entry.Kind != WorkEventKind.GivenBack)) is not { } ended)
            return null;

        var who = ended.Actor == agent ? "You" : await IsPersonAsync(tenantId, ended.Actor, ct) ? "A person" : "Another agent";
        var said = ended.Reason is null ? "." : $": {Quoted(ended.Reason)}";
        return ended.Kind switch
        {
            WorkEventKind.Cancelled => $"{who} cancelled this work{said} Stop working on it, and do not merge what you have.",
            WorkEventKind.TakenAway => $"{who} took this work away from you{said} Stop working on it.",
            WorkEventKind.TakenOver => "Another agent took this work over, because it ran past the time you promised. Stop working on it.",
            WorkEventKind.SentBack => $"{who} sent this work back{said} It is ready for any agent again. Claim it to go on.",
            WorkEventKind.GivenBack => $"{who} gave this work back{said} Claim it again to go on.",
            _ => $"{who} {ended.What} already.",
        };

        static bool Ends(WorkEvent entry) => entry.Kind is WorkEventKind.Cancelled or WorkEventKind.TakenAway or WorkEventKind.TakenOver or WorkEventKind.SentBack
            or WorkEventKind.GivenBack or WorkEventKind.Finished or WorkEventKind.Failed or WorkEventKind.Stuck;
    }

    /// <summary>
    /// Work can start as soon as what it builds on is reported finished, before a person has looked at that. When it is sent back
    /// afterwards, whoever builds on it may be building on something wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> NoLongerFinishedAsync(TenantId tenantId, ProjectId projectId, WorkItem item, CancellationToken ct = default)
    {
        if (item.ReportedState == ReportedExecutionState.NotStarted || item.PlannedState == PlannedWorkState.Cancelled)
            return [];
        var told = new List<string>();
        foreach (var dependency in (await work.ListDependenciesAsync(tenantId, projectId, ct)).Where(entry => entry.WorkItemId == item.Id && !item.GoesOnWithout.Contains(entry.DependsOnId.Value)))
        {
            if (await work.GetWorkItemAsync(tenantId, projectId, dependency.DependsOnId, ct) is not { } below ||
                below.ReportedState == ReportedExecutionState.Completed || below.PlannedState == PlannedWorkState.Cancelled)
                continue;
            var sentBack = WorkHistory.Tell(await work.ListTransitionsAsync(tenantId, projectId, below.Id, ct)).LastOrDefault(entry => entry.Kind == WorkEventKind.SentBack);
            told.Add($"{below.Key} (\"{below.Title}\"), which this work builds on, is no longer finished." +
                     (sentBack is null ? " " : $" A person sent it back{(sentBack.Reason is null ? ". " : $": {Quoted(sentBack.Reason)} ")}") +
                     "Find out whether what you built on it still holds. If you cannot go on without it, release this work and say so.");
        }
        return told;
    }

    /// <summary>What somebody wrote, as a sentence of its own.</summary>
    private static string Quoted(string said) => $"\"{said}\"{(said[^1] is '.' or '!' or '?' ? "" : ".")}";

    private async Task<bool> IsPersonAsync(TenantId tenantId, PrincipalId id, CancellationToken ct) =>
        (await principals.GetByIdAsync(tenantId, id, ct))?.Type == PrincipalType.Human;
}
