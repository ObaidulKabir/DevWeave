using System.Text;
using DevWeave.Application.Abstractions;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <param name="Distinct">False when the commit was already on another branch, as when main is merged into this one.</param>
public sealed record PushedCommit(string Sha, bool Distinct, IReadOnlyList<string> Paths);

/// <param name="Complete">False when GitHub did not list every commit of the push.</param>
public sealed record PushFacts(string Branch, string HeadSha, DateTimeOffset At, IReadOnlyList<PushedCommit> Commits, bool Complete);

/// <summary>
/// Compares a push with the rules of the project (ADR-003, controls A, B, C and E in Watch mode). It writes down what breaks a rule
/// and never blocks. Nothing but the branch name, commit ids and, where people allowed it, the names of changed files is kept.
/// </summary>
public sealed class WatchPushes(
    ISourceControlPolicyRepository policies,
    ISourceControlRepository sourceControl,
    ICoordinationRepository coordination,
    IWorkPlanningRepository work,
    IContentInspector inspector)
{
    /// <summary>A push just before the end of a lease can be dated a little after it.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);
    private const int MaxNamedPaths = 5;
    private const int MaxKeptPaths = 200;

    public static readonly IReadOnlyList<AgentControl> Controls =
        [AgentControl.LeaseBranch, AgentControl.LiveLease, AgentControl.LeaseScope, AgentControl.ChangeSetsFromGitHub];

    /// <summary>Whether any rule of the project is about pushes.</summary>
    public async Task<SourceControlPolicy?> RulesAsync(RepositoryConnection connection, CancellationToken ct) =>
        await policies.GetCurrentAsync(connection.TenantId, connection.ProjectId, ct) is { } policy && Controls.Any(control => policy.ModeOf(control) != ControlMode.Off)
            ? policy : null;

    /// <summary>Notes what it finds, without saving, and says in a sentence what that was.</summary>
    public async Task<string> LookAsync(RepositoryConnection connection, SourceControlPolicy policy, PushFacts push, CancellationToken ct)
    {
        var found = new List<string>();
        var lease = await coordination.GetLeaseByBranchAsync(connection.TenantId, connection.ProjectId, push.Branch, ct);
        if (lease is null)
        {
            if (On(AgentControl.LeaseBranch))
                await LookForLeasedWorkAsync();
            return found.Count > 0 ? Sentence() : "Taken. This branch belongs to no lease, so there is nothing to compare.";
        }

        if (On(AgentControl.LiveLease) && lease.EndsAt is { } end && push.At > end + Grace)
            await NoteAsync(AgentControl.LiveLease, FindingOutcome.Flagged, lease, $"Pushed after the lease had ended, at {end.UtcDateTime:yyyy-MM-dd HH:mm} UTC.");

        var paths = push.Commits.Where(commit => commit.Distinct).SelectMany(commit => commit.Paths).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var readable = connection.ChangedPaths && await IsAllowedAsync(paths, ct);
        if (On(AgentControl.LeaseScope))
            await LookAtScopeAsync();
        if (On(AgentControl.ChangeSetsFromGitHub))
            await TakeChangeSetAsync();
        return found.Count > 0 ? Sentence() : "Taken. This push keeps to the rules.";

        bool On(AgentControl control) => policy.ModeOf(control) != ControlMode.Off;
        string Sentence() => $"Taken, and noted: {string.Join(" ", found)}";

        async Task LookForLeasedWorkAsync()
        {
            if (LeaseBranches.LooksLikeOne(push.Branch))
            {
                await NoteAsync(AgentControl.LeaseBranch, FindingOutcome.Flagged, null, "The branch is named like the branch of a lease, but no lease has it.");
                return;
            }
            var live = await coordination.ListLiveLeasesAsync(connection.TenantId, connection.ProjectId, push.At, ct);
            if (live.Count == 0)
                return;
            var packages = await coordination.ListWorkPackagesByIdsAsync(connection.TenantId, connection.ProjectId, live.Select(entry => entry.WorkPackageId).Distinct().ToArray(), ct);
            var named = WorkReferences.Find(await work.ListWorkItemsAsync(connection.TenantId, connection.ProjectId, ct), push.Branch).Select(id => id.Value).ToHashSet();
            if (packages.FirstOrDefault(package => package.ScopeWorkItemIds.Any(named.Contains)) is not { } package)
                return;
            var branches = live.Where(entry => entry.WorkPackageId == package.Id && entry.Branch is not null).ToArray();
            if (branches.Length > 0)
                await NoteAsync(AgentControl.LeaseBranch, FindingOutcome.Flagged, branches[0],
                    $"The branch names work that is being done under a lease. Pushes for it belong on {string.Join(" or ", branches.Take(3).Select(entry => entry.Branch))}.");
        }

        async Task LookAtScopeAsync()
        {
            const string cannotTell = "so DevWeave cannot say whether they are inside the scope of the lease.";
            if (!connection.ChangedPaths)
                await NoteAsync(AgentControl.LeaseScope, FindingOutcome.Unknown, lease, $"DevWeave may not read the names of changed files in {connection.Repository}, {cannotTell}");
            else if (!readable)
                await NoteAsync(AgentControl.LeaseScope, FindingOutcome.Unknown, lease, $"The names of the changed files did not pass the content policy, {cannotTell}");
            else
            {
                var answer = LeaseScope.Compare(lease.ResourceScope, paths);
                if (answer.Outside.Count > 0 && answer.Certain)
                    await NoteAsync(AgentControl.LeaseScope, FindingOutcome.Flagged, lease,
                        $"Changed {answer.Outside.Count} {(answer.Outside.Count == 1 ? "file" : "files")} outside the scope of the lease ({lease.ResourceScope}): {Some(answer.Outside)}.");
                else if (answer.Outside.Count > 0)
                    await NoteAsync(AgentControl.LeaseScope, FindingOutcome.Unknown, lease, $"The scope of the lease, \"{lease.ResourceScope}\", does not name files or folders, {cannotTell}");
                else if (!push.Complete)
                    await NoteAsync(AgentControl.LeaseScope, FindingOutcome.Unknown, lease, $"The push is so large that GitHub did not list every changed file, {cannotTell}");
            }
        }

        async Task TakeChangeSetAsync()
        {
            var known = await coordination.ListChangeSetsOfPackageAsync(connection.TenantId, connection.ProjectId, lease.WorkPackageId, ct);
            foreach (var reported in known.Where(entry => entry.Origin == ChangeSetOrigin.Agent && push.Commits.Select(commit => commit.Sha).Append(push.HeadSha).Any(entry.IsCommit)))
                reported.SeenOnGitHub(push.At);
            if (known.Any(entry => entry.Origin == ChangeSetOrigin.GitHub && entry.IsCommit(push.HeadSha)))
                return;
            if (await coordination.GetWorkPackageByIdAsync(connection.TenantId, lease.WorkPackageId, ct) is not { } package)
                return;
            // The pointer the campaign is pinned to, or else any the project has for this repository.
            var pinned = (await coordination.ListPinsByCampaignsAsync(connection.TenantId, [package.CampaignId], ct))
                .FirstOrDefault(pin => IsHere(pin.Provider, pin.RepositoryId))?.TargetId;
            var pointer = pinned ?? (await coordination.ListCodebaseTargetsByProjectAsync(connection.TenantId, connection.ProjectId, ct))
                .Where(target => IsHere(target.Provider, target.RepositoryId)).OrderByDescending(target => target.IsPrimary).FirstOrDefault()?.Id;
            if (pointer is null)
            {
                await NoteAsync(AgentControl.ChangeSetsFromGitHub, FindingOutcome.Unknown, lease,
                    $"The push was not recorded as a change set, because the project does not list {connection.Repository} among its repositories.");
                return;
            }
            await coordination.AddChangeSetAsync(ChangeSet.FromGitHub(connection.TenantId, connection.ProjectId, package.Id, pointer, push.Branch, push.HeadSha,
                readable ? paths.Take(MaxKeptPaths).ToArray() : [], push.At), ct);
        }

        bool IsHere(string provider, string repository) =>
            string.Equals(provider, RepositoryConnection.Provider, StringComparison.OrdinalIgnoreCase) && string.Equals(repository, connection.Repository, StringComparison.OrdinalIgnoreCase);

        async Task NoteAsync(AgentControl control, FindingOutcome outcome, TaskLease? about, string says)
        {
            found.Add(says);
            // GitHub can send the same push twice, and people can ask it to.
            if (await sourceControl.HasFindingAsync(connection, control, push.Branch, push.HeadSha, ct))
                return;
            var agent = about is null ? null : (await coordination.GetRuntimeByIdAsync(connection.TenantId, about.RuntimeId, ct))?.PrincipalId;
            sourceControl.Add(SourceControlFinding.Note(connection, control, policy.ModeOf(control), outcome, push.Branch, push.HeadSha,
                about?.WorkPackageId, about?.Id, agent, says, push.At));
        }
    }

    /// <summary>File names are written by people and agents, so they pass the same content policy as everything else that comes in.</summary>
    private async Task<bool> IsAllowedAsync(IReadOnlyList<string> paths, CancellationToken ct) =>
        paths.Count == 0 || (await inspector.InspectAsync(string.Empty, "text/plain", Encoding.UTF8.GetBytes(string.Join('\n', paths)), ct)).Verdict == ContentVerdict.Allow;

    private static string Some(IReadOnlyList<string> paths) =>
        string.Join(", ", paths.Take(MaxNamedPaths)) + (paths.Count > MaxNamedPaths ? $" and {paths.Count - MaxNamedPaths} more" : "");
}
