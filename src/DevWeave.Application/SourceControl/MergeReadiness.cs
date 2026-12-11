using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Lifecycle;
using DevWeave.Contracts.SourceControl.V1;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// Says for each open pull request from the branch of a lease whether everything DevWeave asks for before a merge is there, and
/// what is missing (ADR-003, control F; rules 4, 8 and 9 of docs/control-plane-rules.md). It only says so: people merge on GitHub,
/// and GitHub does not wait for this answer until the check of phase 3 posts it there.
/// </summary>
public sealed class MergeReadiness(
    ISourceControlRepository sourceControl,
    ISourceControlPolicyRepository policies,
    ICoordinationRepository coordination,
    IWorkStatusReader status,
    IWorkPlanningRepository planned,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships)
{
    /// <summary>The rules about pushes that a pull request has to keep to as well, when they are on.</summary>
    private static readonly AgentControl[] AboutPushes = [AgentControl.LiveLease, AgentControl.LeaseScope];

    public async Task<IReadOnlyList<MergeReadinessResponse>> ListAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureCanReadAsync(principals, memberships, tenantId, projectId, actor, ct, tenantMemberships);
        var scope = new AuthorizedScope(tenantId, actor, projectId, "Read what a merge waits for", string.Empty);
        var policy = await policies.GetCurrentAsync(tenantId, projectId, ct);
        var repositories = (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct)).ToDictionary(connection => connection.Id, connection => connection.Repository);
        var decided = (await coordination.ListQueueItemsByProjectAsync(tenantId, projectId, SourceControlReader.MaxRows, ct)).Where(item => item.Status == IntegrationStatus.Accepted).ToArray();
        var accepted = await coordination.ListChangeSetsByIdsAsync(tenantId, projectId, decided.Select(item => item.ChangeSetId).Distinct().ToArray(), ct);
        var acceptedAt = decided.ToLookup(item => item.ChangeSetId, item => item.DecidedAt ?? item.CreatedAt);

        var items = (await planned.ListWorkItemsAsync(tenantId, projectId, ct)).ToDictionary(item => item.Id.Value);

        var answers = new List<MergeReadinessResponse>();
        foreach (var pull in (await sourceControl.ListPullRequestsAsync(tenantId, projectId, SourceControlReader.MaxRows, ct))
                     .Where(pull => pull.State is PullRequestState.Open or PullRequestState.Draft && pull.Branch.Length > 0))
        {
            // A pull request from any other branch is people's own, and no rule is about it.
            if (await coordination.GetLeaseByBranchAsync(tenantId, projectId, pull.Branch, ct) is not { } lease)
                continue;
            var work = await status.GetWorkStatusAsync(scope, lease.WorkPackageId.Value, ct);
            var asks = await AsksAsync(tenantId, projectId, policy, pull, lease, work, work.WorkItemIds.Select(items.GetValueOrDefault).OfType<WorkItem>().ToArray(), accepted, acceptedAt, ct);
            var repository = repositories[pull.ConnectionId];
            answers.Add(new MergeReadinessResponse(repository, pull.Number, $"https://github.com/{repository}/pull/{pull.Number}", pull.Branch, pull.HeadSha,
                work.Id, work.Objective, pull.State == PullRequestState.Draft, asks.All(ask => ask.Met), asks));
        }

        return answers;
    }

    /// <summary>
    /// An agent reports on what it took: the work package, or the work items it stands for. Either report counts, and the newest one
    /// when they do not agree.
    /// </summary>
    public static MergeAskResponse Reported(WorkthroughView? report, IReadOnlyList<WorkItem> items)
    {
        var said = items.Where(item => item.ReportedState is ReportedExecutionState.Completed or ReportedExecutionState.Blocked or ReportedExecutionState.Failed).ToArray();
        var newer = said.Length > 0 && (report is null || said.Max(item => item.UpdatedAt) > report.RecordedAt);
        if (newer && said.FirstOrDefault(item => item.ReportedState != ReportedExecutionState.Completed) is { } stuck)
            return new("Reported", false, $"Its agent reported that {stuck.Key} {(stuck.ReportedState == ReportedExecutionState.Blocked ? "is stuck" : "could not be finished")}.");
        if (newer && said.Length == items.Count || report?.Kind == nameof(WorkthroughKind.Succeeded))
            return new("Reported", true, "Its agent reported that it works.");
        return report is null
            ? new("Reported", false, said.Length > 0 ? $"Its agent reported {said.Length} of {items.Count} pieces of it finished." : "Its agent has not reported yet that it works.")
            : new("Reported", false, $"Its agent is stuck: {report.BlockedReason ?? report.Outcome}");
    }

    private async Task<IReadOnlyList<MergeAskResponse>> AsksAsync(
        TenantId tenantId, ProjectId projectId, SourceControlPolicy? policy, PullRequest pull, TaskLease lease, WorkPackageStatusView work, IReadOnlyList<WorkItem> items,
        IReadOnlyList<ChangeSet> accepted, ILookup<ChangeSetId, DateTimeOffset> acceptedAt, CancellationToken ct)
    {
        var asks = new List<MergeAskResponse>
        {
            // Finished work is closed for agents, but it is still work of the plan.
            work.CanProgress || work is { Status: nameof(WorkPackageStatus.Integrated), OnCurrentPlan: true }
                ? new("OnPlan", true, "The work is part of the current plan.")
                : new("OnPlan", false, $"The work cannot go on: {work.BlockedReason}"),
            Reported(work.LatestWorkthrough, items),
        };

        var ofThisWork = accepted.Where(changeSet => changeSet.WorkPackageId == lease.WorkPackageId).ToArray();
        var newest = ofThisWork.Where(changeSet => changeSet.IsCommit(pull.HeadSha)).ToArray();
        asks.Add(newest.Length > 0
            ? new("Accepted", true, "A person accepted its newest commit for integration.")
            : new("Accepted", false, ofThisWork.Length > 0
                ? "A person accepted an earlier commit. The newest one has to be asked for and accepted as well."
                : "No person accepted its newest commit yet."));

        var on = AboutPushes.Where(control => policy is not null && policy.ModeOf(control) != ControlMode.Off).ToArray();
        if (on.Length > 0)
        {
            // DevWeave does not see whether a later push put an earlier one right. A person who accepted the newest commit after
            // that did look at it. What was noted about the newest commit itself always counts, also when DevWeave could not tell.
            var lastAccepted = newest.SelectMany(changeSet => acceptedAt[changeSet.Id]).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
            var noted = (await sourceControl.ListFindingsAsync(tenantId, projectId, lease.WorkPackageId, SourceControlReader.MaxRows, ct))
                .Where(finding => on.Contains(finding.Control) && finding.Branch == pull.Branch)
                .ToArray();
            var now = noted.Where(finding => finding.CommitSha == pull.HeadSha).ToArray();
            var before = noted.Where(finding => finding.CommitSha != pull.HeadSha && finding.Outcome != FindingOutcome.Unknown && finding.SeenAt > lastAccepted).ToArray();
            asks.Add(now.Length > 0
                ? new("KeepsToRules", false, string.Join(" ", now.Select(finding => finding.Says)))
                : before.Length > 0
                    ? new("KeepsToRules", false, $"An earlier push broke a rule, and DevWeave cannot see whether that was put right: {before[0].Says}")
                    : new("KeepsToRules", true, "Nothing was noted about its pushes."));
        }

        return asks;
    }
}
