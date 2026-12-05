using System.Diagnostics;
using DevWeave.Application.Versioning;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// Build identity of the running API, so an owner can check what is deployed before re-testing a reported
/// fix. It needs a signed-in caller, like the rest of the control plane, and reports nothing secret.
/// The version and commit are the DevWeave build's (<see cref="DevWeaveBuild"/>), the same the MCP server reports.
/// </summary>
public static class VersionEndpoints
{
    public static IEndpointRouteBuilder MapVersionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/version", () => Results.Ok(Describe())).RequireAuthorization();
        return endpoints;
    }

    internal static object Describe() => new
    {
        service = "devweave-api",
        version = DevWeaveBuild.Version,
        commit = DevWeaveBuild.Commit,
        startedAt = Process.GetCurrentProcess().StartTime.ToUniversalTime(),
    };
}
