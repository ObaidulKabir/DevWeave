using DevWeave.Application.Abstractions;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Api.Security;

/// <summary>
/// A runtime belongs to the agent that registered it. Over MCP, <c>register_runtime</c> always records
/// the caller as the owner. The REST coordination routes take a runtime id from the body, the path or
/// <c>X-Runtime-Id</c>, so they check here that an agent names only a runtime of its own. Leases trust
/// the runtime's owner (a workthrough is allowed for whoever owns the runtime that held the lease), so a
/// lease taken on someone else's runtime would let one agent act as another.
/// </summary>
internal static class AgentRuntimeOwnership
{
    public const string OtherAgentsRuntime =
        "This runtime belongs to another agent. Register your own runtime and use its id.";

    public const string OtherAgentsName =
        "An agent can register a runtime only in its own name. Leave agentPrincipalId out or send your own principal id.";

    public static bool IsAgent(HttpContext http) =>
        string.Equals(
            http.User.FindFirst(AuthClaims.PrincipalType)?.Value,
            nameof(PrincipalType.AiAgent),
            StringComparison.Ordinal);

    /// <summary>
    /// Returns HTTP 403 when an agent names a runtime that another principal registered, or null when the
    /// call may go on. People pass: the tenant membership middleware already decides what they may do.
    /// An unknown runtime, or one in another project, is left to the service, which answers 404 as before.
    /// </summary>
    public static async Task<IResult?> RefuseOtherAgentsRuntimeAsync(
        HttpContext http,
        ICoordinationRepository repository,
        Guid tenantId,
        Guid projectId,
        Guid runtimeId,
        CancellationToken ct)
    {
        if (!IsAgent(http) || runtimeId == Guid.Empty)
            return null;

        var runtime = await repository.GetRuntimeByIdAsync(new TenantId(tenantId), new RuntimeId(runtimeId), ct);
        if (runtime is null || runtime.ProjectId != new ProjectId(projectId))
            return null;

        return runtime.PrincipalId == AuthenticatedPrincipal.GetId(http)
            ? null
            : Forbidden(OtherAgentsRuntime);
    }

    /// <summary>An explicit JSON 403: the bearer Forbid result turns into HTTP 500 in this API.</summary>
    public static IResult Forbidden(string message) =>
        Results.Json(new { error = message }, statusCode: StatusCodes.Status403Forbidden);
}
