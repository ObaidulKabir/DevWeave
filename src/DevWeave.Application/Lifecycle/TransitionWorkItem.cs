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

    public async Task<WorkItemChange> ChangePlannedAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PlannedWorkState state, PrincipalId actorId, string reason,
        int expectedVersion, CancellationToken ct = default)
    {
        var isPerson = await IsPersonAsync(tenantId, actorId, ct);
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct, item =>
        {
            if (state != PlannedWorkState.Cancelled)
                return [item.ChangePlannedState(state, actorId, reason, expectedVersion)];
            if (!isPerson && item.ReportedState == ReportedExecutionState.InProgress && item.ReportedBy != actorId)
                throw new InvalidOperationException("Another agent is building this. Ask a person to cancel it.");
            return item.Cancel(actorId, reason, expectedVersion);
        });
    }

    /// <summary>
    /// Lets work start although something it waits for was cancelled. Until a person decides this it would wait for ever, because
    /// cancelled work is never finished.
    /// </summary>
    public async Task<WorkItemChange> GoOnWithoutCancelledAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion, CancellationToken ct = default)
    {
        var cancelled = new List<WorkItem>();
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: true, ct,
            item => cancelled.Count > 0
                ? [item.GoOnWithout(cancelled, actorId, reason, expectedVersion)]
                : throw new ConflictException("This work does not wait for anything that was cancelled."),
            async (item, token) =>
            {
                foreach (var dependency in (await _work.ListDependenciesAsync(tenantId, projectId, token)).Where(entry => entry.WorkItemId == itemId))
                {
                    if (!item.GoesOnWithout.Contains(dependency.DependsOnId.Value) &&
                        await _work.GetWorkItemAsync(tenantId, projectId, dependency.DependsOnId, token) is { } below && WorkClaims.WillNeverFinish(below))
                        cancelled.Add(below);
                }
            });
    }

    /// <summary>An agent can report about its own work, and nobody else's. A person can report about any.</summary>
    public async Task<WorkItemChange> ReportAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, ReportedExecutionState state, PrincipalId actorId, string reason,
        int expectedVersion, CancellationToken ct = default)
    {
        var isPerson = await IsPersonAsync(tenantId, actorId, ct);
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: false, ct, item =>
        {
            if (!isPerson)
                item.EnsureAgentMayReport(actorId);
            return item.Report(state, actorId, reason, expectedVersion);
        });
    }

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
    /// (project Owner or Admin) may release anyone's, which is how stuck work is freed, and offer work again that agents gave back
    /// too often. <paramref name="stopping"/> means that the agent stops for a reason that has nothing to do with the work.
    /// </summary>
    public async Task<WorkItemChange> ReleaseAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, string reason, int expectedVersion,
        bool stopping = false, CancellationToken ct = default)
    {
        var isPerson = await IsPersonAsync(tenantId, actorId, ct);
        return await ExecuteAsync(tenantId, projectId, itemId, actorId, reviewerOnly: isPerson, ct,
            item => [item.Release(actorId, reason, expectedVersion, mayReleaseAny: isPerson, cannotDo: !stopping)]);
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

    private async Task<bool> IsPersonAsync(TenantId tenantId, PrincipalId actorId, CancellationToken ct) =>
        await _principals.GetByIdAsync(tenantId, actorId, ct) is { IsActive: true, Type: PrincipalType.Human };

    private async Task<WorkItemChange> ExecuteAsync(TenantId tenantId, ProjectId projectId,
        WorkItemId itemId, PrincipalId actorId, bool reviewerOnly, CancellationToken ct,
        Func<WorkItem, IReadOnlyList<WorkItemTransition>> transition, Func<WorkItem, CancellationToken, Task>? first = null)
    {
        var principal = await _principals.GetByIdAsync(tenantId, actorId, ct);
        if (principal is null || !principal.IsActive ||
            (reviewerOnly && principal.Type != PrincipalType.Human))
            throw new NotFoundException($"Principal '{actorId}' was not found within tenant '{tenantId}'.");
        await ProjectWorkAuthorization.EnsureMemberAsync(_memberships, tenantId, projectId, actorId,
            reviewerOnly, ct);
        var item = await _work.GetWorkItemAsync(tenantId, projectId, itemId, ct)
            ?? throw new NotFoundException($"Work item '{itemId}' was not found within project '{projectId}'.");
        if (first is not null)
            await first(item, ct);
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
