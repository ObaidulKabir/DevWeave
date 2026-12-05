using System.Reflection;

namespace DevWeave.Application.Versioning;

/// <summary>
/// Which DevWeave build is running: its version (MAJOR.MINOR.BUILD, see docs/version-policy.md) and the commit it
/// was built from. The build stamps the version into every product assembly; the commit comes from the assembly's
/// informational version ("1.4.84+abc1234") or, failing that, the DEVWEAVE_BUILD_COMMIT environment variable.
/// The API's /version and the MCP server report the same values.
/// </summary>
public static class DevWeaveBuild
{
    static DevWeaveBuild()
    {
        var info = typeof(DevWeaveBuild).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0-dev";
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        Version = plus >= 0 ? info[..plus] : info;
        Commit = Known(plus >= 0 ? info[(plus + 1)..] : null)
                 ?? Known(Environment.GetEnvironmentVariable("DEVWEAVE_BUILD_COMMIT"));
    }

    /// <summary>The DevWeave version, for example 1.4.84, or 1.4.0-dev for a build without git.</summary>
    public static string Version { get; }

    /// <summary>The commit the build came from, or null when the build did not record one.</summary>
    public static string? Commit { get; }

    private static string? Known(string? value) =>
        string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "unknown", StringComparison.OrdinalIgnoreCase)
            ? null
            : value.Trim();
}
