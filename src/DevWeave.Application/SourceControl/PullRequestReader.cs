using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

public enum TestState
{
    /// <summary>GitHub has said nothing about tests of the newest commit.</summary>
    None = 1,
    Running = 2,
    Passed = 3,
    Failed = 4,
}

/// <summary>A pull request for a piece of work, with the tests of its newest commit.</summary>
public sealed record PullRequestView(
    string Repository,
    int Number,
    string Title,
    string Branch,
    PullRequestState State,
    TestState Tests,
    IReadOnlyList<CommitCheck> Failed,
    DateTimeOffset UpdatedAt)
{
    public string Url => $"https://github.com/{Repository}/pull/{Number}";
    public bool IsOpen => State is PullRequestState.Open or PullRequestState.Draft;
}

/// <summary>
/// What GitHub says about a project's work. <see cref="Connected"/> tells "nothing yet" from "nobody asked GitHub".
/// <see cref="ReadsTitles"/> says whether a connected repository lets a pull request's title name work.
/// </summary>
public sealed record ProjectPullRequests(bool Connected, bool ReadsTitles, ILookup<Guid, PullRequestView> ByWork)
{
    public IReadOnlyList<PullRequestView> For(WorkItemId work) => ByWork[work.Value].ToArray();
}

/// <summary>Puts pull requests and their tests together, work by work. It checks no permission: callers may already read the work.</summary>
public sealed class PullRequestReader(ISourceControlRepository sourceControl)
{
    public async Task<ProjectPullRequests> ReadAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        var connections = (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct)).ToDictionary(connection => connection.Id);
        if (connections.Count == 0)
            return new ProjectPullRequests(false, false, Array.Empty<PullRequestView>().ToLookup(_ => Guid.Empty));

        var pullRequests = await sourceControl.ListWithWorkAsync(tenantId, projectId, ct);
        var checks = (await sourceControl.ListChecksAsync(tenantId, projectId, pullRequests.Select(pullRequest => pullRequest.HeadSha).Distinct().ToArray(), ct))
            .ToLookup(check => (check.ConnectionId, check.Sha));
        // What is still open matters most, then what was merged, and what was given up last.
        var views = pullRequests
            .OrderBy(pullRequest => pullRequest.State is PullRequestState.Open or PullRequestState.Draft ? 0 : (int)pullRequest.State)
            .ThenByDescending(pullRequest => pullRequest.UpdatedAt)
            .SelectMany(pullRequest => pullRequest.WorkItemIds.Select(work => (Work: work,
                View: View(connections[pullRequest.ConnectionId].Repository, pullRequest, checks[(pullRequest.ConnectionId, pullRequest.HeadSha)].ToArray()))));
        return new ProjectPullRequests(connections.Values.Any(connection => connection.IsConnected),
            connections.Values.Any(connection => connection is { IsConnected: true, PullRequestTitles: true }),
            views.ToLookup(entry => entry.Work, entry => entry.View));
    }

    private static PullRequestView View(string repository, PullRequest pullRequest, IReadOnlyList<CommitCheck> checks)
    {
        var failed = checks.Where(check => check.Result == CheckResult.Failed).OrderBy(check => check.Name, StringComparer.Ordinal).ToArray();
        var tests = failed.Length > 0 ? TestState.Failed
            : checks.Any(check => check.Result == CheckResult.Running) ? TestState.Running
            : checks.Any(check => check.Result == CheckResult.Passed) ? TestState.Passed
            : TestState.None;
        return new PullRequestView(repository, pullRequest.Number, pullRequest.Title, pullRequest.Branch, pullRequest.State, tests, failed, pullRequest.UpdatedAt);
    }
}
