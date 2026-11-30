using System.Diagnostics;
using System.Reflection;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// Build identity of the running API, so an owner can check what is deployed before re-testing a reported
/// fix. It needs a signed-in caller, like the rest of the control plane, and reports nothing secret.
/// The commit comes from the assembly's informational version when the build supplied one
/// (SourceRevisionId) or from the DEVWEAVE_BUILD_COMMIT environment variable.
/// </summary>
public static class VersionEndpoints
{
    public static IEndpointRouteBuilder MapVersionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/version", () => Results.Ok(Describe())).RequireAuthorization();
        return endpoints;
    }

    internal static object Describe()
    {
        var info = typeof(VersionEndpoints).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        var version = plus >= 0 ? info[..plus] : info;
        var commit = plus >= 0 ? info[(plus + 1)..] : Environment.GetEnvironmentVariable("DEVWEAVE_BUILD_COMMIT");

        return new
        {
            service = "devweave-api",
            version,
            commit = string.IsNullOrWhiteSpace(commit) ? null : commit,
            startedAt = Process.GetCurrentProcess().StartTime.ToUniversalTime(),
        };
    }
}
