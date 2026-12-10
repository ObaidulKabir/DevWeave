namespace DevWeave.Contracts.SourceControl.V1;

/// <summary>The repository as owner/name, or its address on github.com.</summary>
public sealed record ConnectRepositoryRequest(string Repository);

/// <summary>
/// A connected repository. Path is where GitHub sends its messages, after the server's own address. PullRequestTitles says whether
/// DevWeave may keep pull request titles and find work by them; without it only the branch name counts.
/// </summary>
public sealed record RepositoryResponse(Guid Id, string Repository, string Path, DateTimeOffset ConnectedAt, DateTimeOffset? LastHeardAt,
    bool PullRequestTitles);

/// <summary>What GitHub may tell DevWeave about pull requests besides numbers, states, branch names and tests.</summary>
public sealed record AllowedRepositoryDataRequest(bool PullRequestTitles);

/// <summary>A repository that was just connected, with the secret to paste into GitHub. It is not shown again.</summary>
public sealed record ConnectedRepositoryResponse(RepositoryResponse Repository, string Secret);

/// <summary>
/// A pull request that names a piece of work. State is Open, Draft, Merged or Closed. Tests is None, Running, Passed or Failed,
/// for the newest commit.
/// </summary>
public sealed record PullRequestResponse(string Repository, int Number, string Title, string Url, string Branch, string State, string Tests,
    IReadOnlyList<FailedTestResponse> Failed, DateTimeOffset UpdatedAt);

public sealed record FailedTestResponse(string Name, string? Url);
