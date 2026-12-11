using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Coordination;

/// <summary>
/// An Owner or Admin stops one agent in a project at once, and lets it work again (rule 11 of docs/control-plane-rules.md).
/// Stopping also frees what the agent held, so that somebody else can go on with it: its leases end, and the work it had
/// started goes back to the list. What it reported and recorded before stays as it is.
/// </summary>
public sealed class AgentStops(
    ICoordinationRepository coordination,
    IPrincipalRepository principals,
    IWorkPlanningRepository work,
    IContentInspector inspector,
    IAuditRepository audit,
    IUnitOfWork unitOfWork)
{
    public const string Stopped =
        "An Owner or Admin stopped this agent in this project (kill switch). Stop working. Nothing you send is recorded until they let you work again.";
    public const int MaxReasonLength = 500;

    public async Task<IReadOnlyList<AgentStopView>> ListAsync(TenantId tenant, ProjectId project, CancellationToken ct = default) =>
        (await coordination.ListActiveKillSwitchesAsync(tenant, project, KillSwitchTargetType.AgentPrincipal, ct)).Select(View).ToArray();

    public Task<bool> IsStoppedAsync(TenantId tenant, ProjectId project, PrincipalId agent, CancellationToken ct = default) =>
        coordination.IsTargetKilledAsync(tenant, project, KillSwitchTargetType.AgentPrincipal, agent.Value, ct);

    public async Task<AgentStopView> StopAsync(
        TenantId tenant, ProjectId project, PrincipalId actor, PrincipalId agentId, string reason, CancellationToken ct = default)
    {
        var why = await RequireReasonAsync(reason, ct);
        var agent = await principals.GetByIdAsync(tenant, agentId, ct);
        if (agent is null || agent.Type != PrincipalType.AiAgent)
            throw new NotFoundException("Agent was not found.");
        var holding = (await coordination.ListActiveKillSwitchesAsync(tenant, project, KillSwitchTargetType.AgentPrincipal, ct))
            .FirstOrDefault(stop => stop.TargetId == agentId.Value);
        if (holding is not null)
            return View(holding);

        var stop = CoordinationKillSwitch.Activate(tenant, project, KillSwitchTargetType.AgentPrincipal, agentId.Value, why, actor);
        await coordination.AddKillSwitchAsync(stop, ct);

        var freed = 0;
        foreach (var runtime in (await coordination.ListRuntimesByProjectAsync(tenant, project, ct)).Where(runtime => runtime.PrincipalId == agentId))
            foreach (var lease in await coordination.ListActiveLeasesByRuntimeAsync(tenant, runtime.Id, ct))
            {
                lease.Revoke();
                freed++;
            }
        foreach (var started in (await work.ListWorkItemsAsync(tenant, project, ct))
                     .Where(item => item.ReportedState == ReportedExecutionState.InProgress && item.ReportedBy == agentId))
        {
            // The list is for reading only. This one is changed, so it is read again.
            if (await work.GetWorkItemAsync(tenant, project, started.Id, ct) is not { } item)
                continue;
            await work.AddTransitionsAsync([item.Release(actor, $"The agent was stopped: {why}", item.Version, mayReleaseAny: true)], ct);
            freed++;
        }

        await RecordAsync(tenant, project, actor, "agent.stopped", agent, why, freed, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return View(stop);
    }

    public async Task LetWorkAgainAsync(TenantId tenant, ProjectId project, PrincipalId actor, Guid stopId, CancellationToken ct = default)
    {
        var stop = await coordination.GetKillSwitchAsync(tenant, stopId, ct);
        if (stop is null || stop.ProjectId != project || stop.TargetType != KillSwitchTargetType.AgentPrincipal)
            throw new NotFoundException("Nothing is stopped under this id in this project.");
        if (!stop.IsActive)
            return;

        stop.Deactivate();
        var agent = await principals.GetByIdAsync(tenant, new PrincipalId(stop.TargetId), ct);
        await RecordAsync(tenant, project, actor, "agent.resumed", agent, null, null, ct);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task<string> RequireReasonAsync(string? reason, CancellationToken ct)
    {
        var why = reason?.Trim() ?? string.Empty;
        if (why.Length is 0 or > MaxReasonLength)
            throw new ArgumentException($"Say why, in at most {MaxReasonLength} characters.");
        var inspection = await inspector.InspectAsync(string.Empty, "text/plain", Encoding.UTF8.GetBytes(why), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ArgumentException($"The content policy does not allow this reason. {string.Join(" ", inspection.Reasons)}");
        return why;
    }

    private Task RecordAsync(TenantId tenant, ProjectId project, PrincipalId actor, string action, Principal? agent, string? reason, int? freed, CancellationToken ct) =>
        audit.AddAsync(AuditRecord.Record(tenant, actor, action, "Agent", agent?.Id.Value.ToString() ?? "unknown",
            JsonSerializer.Serialize(new { projectId = project.Value, subject = agent?.Alias ?? agent?.Email, reason, freed })), ct);

    private static AgentStopView View(CoordinationKillSwitch stop) =>
        new(stop.Id, stop.TargetId, stop.Reason, stop.CreatedBy.Value, stop.CreatedAt);
}
