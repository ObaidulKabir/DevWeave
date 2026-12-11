using DevWeave.Application.Abstractions;
using DevWeave.Application.Projects;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Planning;

/// <summary>Why a piece of work is not part of the plan version that is locked now.</summary>
public enum OutsidePlanReason
{
    /// <summary>No plan version was locked in this project yet.</summary>
    NoLockedPlan,

    /// <summary>The work does not say which requirement it builds.</summary>
    NamesNoRequirement,

    /// <summary>It builds a requirement, or a version of one, that the locked plan does not hold.</summary>
    NotInLockedPlan,
}

/// <summary>Work that has not started and is not part of the locked plan.</summary>
public sealed record WorkOutsidePlan(Guid Id, string Key, string Title, string Reason);

/// <summary>How the work of a project that has not started fits its locked plan. Version 0 means that none is locked.</summary>
public sealed record ProjectPlanCoverage(Guid ProjectId, int PlanVersion, int Waiting, IReadOnlyList<WorkOutsidePlan> Outside, string? Version = null);

/// <summary>
/// Compares work with the plan version that is locked now (rule 5 of docs/control-plane-rules.md): each piece of work names
/// the requirements it builds, and the plan holds exactly those versions of them.
/// </summary>
public sealed class PlanCoverage(
    ListProjectsForTenant projects,
    ICoordinationRepository coordination,
    IWorkPlanningRepository work,
    IPlanDesignRepository plans)
{
    /// <summary>Every project the reader may see that is not archived.</summary>
    public async Task<IReadOnlyList<ProjectPlanCoverage>> ListAsync(
        TenantId tenantId, PrincipalId readerId, bool platformAdmin, CancellationToken ct = default)
    {
        var coverage = new List<ProjectPlanCoverage>();
        foreach (var project in await projects.ExecuteAsync(tenantId, readerId, platformAdmin, ct))
        {
            if (project.Status != ProjectStatus.Archived)
                coverage.Add(await OfProjectAsync(tenantId, project.Id, ct));
        }

        return coverage;
    }

    private async Task<ProjectPlanCoverage> OfProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct)
    {
        var current = (await coordination.ListBaselinesByProjectAsync(tenantId, projectId, ct)).MaxBy(baseline => baseline.ExpectedPlanVersion);
        var builds = (await plans.ListLinksAsync(tenantId, projectId, ct)).ToLookup(link => link.WorkItemId);
        var waiting = (await work.ListWorkItemsAsync(tenantId, projectId, ct)).Where(IsWaiting).ToList();
        var outside = waiting
            .Select(item => (item, reason: ReasonOutside(current, builds[item.Id])))
            .Where(entry => entry.reason is not null)
            .OrderBy(entry => entry.item.Key, StringComparer.Ordinal)
            .Select(entry => new WorkOutsidePlan(entry.item.Id.Value, entry.item.Key, entry.item.Title, entry.reason.ToString()!))
            .ToList();
        return new ProjectPlanCoverage(projectId.Value, current?.ExpectedPlanVersion ?? 0, waiting.Count, outside, current?.Label);
    }

    /// <summary>Null when the plan that is locked now holds everything the work builds.</summary>
    public static OutsidePlanReason? ReasonOutside(PlanBaseline? current, IEnumerable<PlanWorkLink> builds)
    {
        if (current is null)
            return OutsidePlanReason.NoLockedPlan;

        var revisions = builds.Select(link => link.RevisionId.Value).ToList();
        if (revisions.Count == 0)
            return OutsidePlanReason.NamesNoRequirement;

        return revisions.All(current.ApprovedRevisionIds.Contains) ? null : OutsidePlanReason.NotInLockedPlan;
    }

    private static bool IsWaiting(WorkItem item) =>
        item.ReportedState == ReportedExecutionState.NotStarted && item.PlannedState is PlannedWorkState.Planned or PlannedWorkState.Ready;
}
