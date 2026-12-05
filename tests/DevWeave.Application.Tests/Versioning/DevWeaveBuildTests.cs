using System.Text.RegularExpressions;
using DevWeave.Application.Versioning;

namespace DevWeave.Application.Tests.Versioning;

/// <summary>Every build carries one DevWeave version, MAJOR.MINOR.BUILD, whose MAJOR.MINOR is the VERSION file's.</summary>
public sealed class DevWeaveBuildTests
{
    [Fact]
    public void The_version_is_major_minor_build()
    {
        Assert.Matches(new Regex(@"^\d+\.\d+\.\d+(-dev)?$"), DevWeaveBuild.Version);
    }

    [Fact]
    public void Major_and_minor_come_from_the_VERSION_file()
    {
        var baseVersion = File.ReadAllText(Path.Combine(RepoRoot(), "VERSION")).Trim();
        Assert.Matches(new Regex(@"^\d+\.\d+$"), baseVersion);
        Assert.StartsWith(baseVersion + ".", DevWeaveBuild.Version, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_commit_is_not_reported_as_a_commit()
    {
        Assert.NotEqual("unknown", DevWeaveBuild.Commit);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DevWeave.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
