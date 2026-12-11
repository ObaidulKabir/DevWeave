using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Lifecycle;

public sealed record WorkItemChange(WorkItem Item, IReadOnlyList<WorkItemId> DependsOn,
    IReadOnlyList<WorkItemTransition> Transitions);

public sealed class TransitionWorkItem
{
    private readonly IWorkPlanningRepository _work;
    private readonly IPrincipalRepository _principals;
    private readonly IProjectMembershipRepository _memberships;
    private readonly IProjectRepository _projects;
    private readonly IUnitOfWork _unitOfWork;

    public TransitionWorkItem(IWorkPlanningRepository work, IPrincipalRepository principals,
        IProjectMembershipRepository memberships, IProjectRepository projects, IUnitOfWork unitOfWork)
    {
        _work = work;
        _principals = principals;
        _memberships = memberships;
        _projects = projects;
        _unitOfWork = unitOfWork;
    }

    /// <summary>
    /// What is planned is decided by people (rules 2 and 3 of docs/control-plane-rules.md). An agent says whether planned work is
    /// ready to start, and nothing else: cancelling it, bringing it back or taking it off the list is not its decision.
    /// </summary>
    public async Task<WorkItemChange> ChangePlannedAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PlannedWorkState state, PrincipalId actorId, string reason,
        int expectedVersion, CancellationToken ct = default)
    {
        var byAgent = (await _principals.GetByIdAsync(tenantId, actorId, ct))?.Type == PrincipalType.AiAgent;
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct, item =>
        {
            if (byAgent && !(IsWaiting(item.PlannedState) && IsWaiting(state)))
                throw new UnauthorizedTenantException(
                    "An agent can only say that planned work is Planned or Ready. An Owner or Admin cancels it or brings it back: tell them why in a message or in your report. For how far it is, use report_work_item.");
            return [item.ChangePlannedState(state, actorId, reason, expectedVersion)];
        });

        static bool IsWaiting(PlannedWorkState planned) => planned is PlannedWorkState.Planned or PlannedWorkState.Ready;
    }

    public Task<WorkItemChange> ReportAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, ReportedExecutionState state, PrincipalId actorId, string reason,
        int expectedVersion, CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct,
            item => item.Report(state, actorId, reason, expectedVersion));

    /// <summary>Takes the work with the holder's estimated earliest and latest finish time.</summary>
    public Task<WorkItemChange> StartWorkAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        DateTimeOffset finishFrom, DateTimeOffset finishBy, CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct,
            item => item.StartWork(actorId, reason, expectedVersion, finishFrom, finishBy));

    /// <summary>
    /// The holder shows it is still working, so the claim is not taken for abandoned. Passing a new finish time
    /// extends the deadline; a bare note records progress and leaves the deadline as it was.
    /// </summary>
    public Task<WorkItemChange> TouchAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string note, int expectedVersion,
        DateTimeOffset? finishFrom = null, DateTimeOffset? finishBy = null,
        CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct,
            item => [item.Touch(actorId, note, expectedVersion, finishFrom, finishBy)]);

    /// <summary>Another agent takes over work that went quiet and commits to its own estimate; the takeover is recorded and counted.</summary>
    public Task<WorkItemChange> ReclaimAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        DateTimeOffset? finishFrom = null, DateTimeOffset? finishBy = null,
        CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct,
            item => [item.Reclaim(actorId, reason, expectedVersion, finishFrom, finishBy)]);

    /// <summary>
    /// Returns work to the pool. The holder may release its own claim; a person with review authority
    /// (project Owner or Admin) may release anyone's, which is how stuck work is freed.
    /// </summary>
    public async Task<WorkItemChange> ReleaseAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        CancellationToken ct = default)
    {
        var principal = await _principals.GetByIdAsync(tenantId, actorId, ct);
        var isPerson = principal is { IsActive: true, Type: PrincipalType.Human };
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: isPerson, ct,
            item => [item.Release(actorId, reason, expectedVersion, mayReleaseAny: isPerson)]);
    }

    /// <summary>
    /// A reviewer returns work that was reported finished, stuck or failed, so that any agent can take it again. What was
    /// checked or approved no longer counts.
    /// </summary>
    public Task<WorkItemChange> SendBackAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: true, ct,
            item => item.SendBack(actorId, reason, expectedVersion));

    public Task<WorkItemChange> VerifyAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: true, ct,
            item => [item.Verify(actorId, reason, expectedVersion)]);

    public async Task<WorkItemChange> ApproveAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        CancellationToken ct = default)
    {
        var project = await _projects.GetByIdAsync(tenantId, projectId, ct)
            ?? throw new NotFoundException($"Project '{projectId}' was not found within tenant '{tenantId}'.");
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: true, ct,
            item => [item.Approve(actorId, reason, expectedVersion, project.AllowsSoloApproval)]);
    }

    public Task<WorkItemChange> RejectApprovalAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        CancellationToken ct = default) =>
        ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: true, ct,
            item => [item.RejectApproval(actorId, reason, expectedVersion)]);

    private async Task<WorkItemChange> ExecuteAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, bool reviewerOnly, CancellationToken ct,
        Func<WorkItem, IReadOnlyList<WorkItemTransition>> transition)
    {
        var principal = await _principals.GetByIdAsync(tenantId, actorId, ct);
        if (principal is null || !principal.IsActive ||
            (reviewerOnly && principal.Type != PrincipalType.Human))
            throw new NotFoundException($"Principal '{actorId}' was not found within tenant '{tenantId}'.");
        await ProjectWorkAuthorization.EnsureMemberAsync(_memberships, tenantId, projectId, actorId,
            reviewerOnly, ct);
        var item = await _work.GetWorkItemAsync(tenantId, projectId, itemId, ct)
            ?? throw new NotFoundException($"Work item '{itemId}' was not found within project '{projectId}'.");
        var events = transition(item);
        await _work.AddTransitionsAsync(events, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        var dependencies = await _work.ListDependenciesAsync(tenantId, projectId, ct);
        return new WorkItemChange(item,
            dependencies.Where(dependency => dependency.WorkItemId == itemId)
                .Select(dependency => dependency.DependsOnId).ToArray(),
            events);
    }
}
