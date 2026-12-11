using System.Globalization;
using System.Text.RegularExpressions;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// Addresses on github.com for what agents and people wrote. Each part is checked first, so nothing they typed can send a reader
/// anywhere else. Null when there is no such address.
/// </summary>
public static partial class GitHubLinks
{
    public static string? Repository(string? provider, string? repositoryId) =>
        string.Equals(provider, "github", StringComparison.OrdinalIgnoreCase) && repositoryId is not null && OwnerAndName().IsMatch(repositoryId)
            ? $"https://github.com/{repositoryId}"
            : null;

    public static string? Commit(string? provider, string? repositoryId, string commitSha) =>
        Repository(provider, repositoryId) is { } repository && Sha().IsMatch(commitSha) ? $"{repository}/commit/{commitSha}" : null;

    /// <summary>Agents name a pull request as github:pr/42. A branch name or anything else is not one.</summary>
    public static string? PullRequest(string? provider, string? repositoryId, string providerRef) =>
        Repository(provider, repositoryId) is { } repository && PullRequestRef().Match(providerRef.Trim()) is { Success: true } match
            ? string.Create(CultureInfo.InvariantCulture, $"{repository}/pull/{match.Groups[1].Value}")
            : null;

    [GeneratedRegex(@"^(?!\.)[A-Za-z0-9_.-]+/(?!\.\.?$)[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerAndName();

    [GeneratedRegex("^[0-9a-fA-F]{7,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha();

    [GeneratedRegex("^(?:github:)?(?:pr|pull)/([1-9][0-9]{0,8})$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PullRequestRef();
}
