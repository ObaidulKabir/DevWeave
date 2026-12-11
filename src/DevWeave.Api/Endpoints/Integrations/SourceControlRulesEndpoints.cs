using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.SourceControl;
using DevWeave.Contracts.SourceControl.V1;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Api.Endpoints.Integrations;

/// <summary>The rules a project sets for how agents use GitHub (ADR-003). Agents read theirs with the tool get_source_control_rules.</summary>
public static class SourceControlRulesEndpoints
{
    public static IEndpointRouteBuilder MapSourceControlRulesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}/projects/{projectId:guid}/source-control")
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/policy", ReadAsync);
        group.MapPut("/policy", ChangeAsync);
        group.MapGet("/findings", ListFindingsAsync);
        group.MapGet("/merge-readiness", ListMergeReadinessAsync);
        return endpoints;
    }

    private static async Task<IResult> ReadAsync(Guid tenantId, Guid projectId, HttpContext http, SourceControlRules rules, CancellationToken ct)
    {
        try { return Results.Ok(await DescribeAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), rules, ct)); }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> ListFindingsAsync(Guid tenantId, Guid projectId, HttpContext http, SourceControlReader reader, CancellationToken ct)
    {
        try { return Results.Ok(await reader.ListFindingsAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), ct)); }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> ListMergeReadinessAsync(Guid tenantId, Guid projectId, HttpContext http, MergeReadiness readiness, CancellationToken ct)
    {
        try { return Results.Ok(await readiness.ListAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), ct)); }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> ChangeAsync(Guid tenantId, Guid projectId, ChangeSourceControlRulesRequest request, HttpContext http,
        SourceControlRules rules, CancellationToken ct)
    {
        try
        {
            var actor = AuthenticatedPrincipal.GetId(http);
            await rules.ChangeAsync(new(tenantId), new(projectId), actor, request.ExpectedVersion, Read(request.Modes), request.Reason, ct);
            return Results.Ok(await DescribeAsync(new(tenantId), new(projectId), actor, rules, ct));
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    /// <summary>Only the names count. A number would also parse, and nobody can see what it stands for.</summary>
    private static Dictionary<AgentControl, ControlMode> Read(IReadOnlyDictionary<string, string>? modes)
    {
        var read = new Dictionary<AgentControl, ControlMode>();
        foreach (var (control, mode) in modes ?? new Dictionary<string, string>())
        {
            if (!Enum.GetNames<AgentControl>().Contains(control))
                throw new ArgumentException("There is no such control.");
            if (!Enum.GetNames<ControlMode>().Contains(mode))
                throw new ArgumentException("A control is Off, Watch or Enforce.");
            read[Enum.Parse<AgentControl>(control)] = Enum.Parse<ControlMode>(mode);
        }
        return read;
    }

    private static async Task<SourceControlRulesResponse> DescribeAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, SourceControlRules rules, CancellationToken ct)
    {
        var history = await rules.HistoryAsync(tenantId, projectId, actor, ct);
        var current = history.Count > 0 ? history[0] : null;
        return new(current?.Version ?? 0,
            (await rules.OfferedAsync(tenantId, projectId, current, ct)).Select(info => new AgentControlResponse(info.Control.ToString(), info.Name, info.Says,
                (current?.ModeOf(info.Control) ?? ControlMode.Off).ToString(), info.Modes.Select(mode => mode.ToString()).ToArray(), info.Needs)).ToArray(),
            history.Select(policy => new SourceControlRulesVersionResponse(policy.Version,
                policy.Modes.ToDictionary(entry => entry.Key.ToString(), entry => entry.Value.ToString()),
                policy.ChangedBy.Value, policy.ChangedAt, policy.Reason)).ToArray());
    }
}
