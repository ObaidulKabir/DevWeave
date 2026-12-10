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

/// <summary>
/// A commit an agent reported for a work package. The links are there only when the repository is on GitHub and what the agent
/// wrote can be turned into one. DevWeave has not checked any of it with GitHub.
/// </summary>
public sealed record ChangeSetResponse(Guid Id, Guid WorkPackageId, string? PackageKey, string? PackageObjective, Guid? CampaignId,
    IReadOnlyList<Guid> WorkItemIds, string? Provider, string? RepositoryId, string? TargetBranch, string CommitSha, string? CommitUrl,
    string ProviderRef, string? PullRequestUrl, IReadOnlyList<string> ChangedPaths, DateTimeOffset RecordedAt);

/// <summary>
/// A change set somebody asked to integrate. Status is Queued, Processing, Reviewed, Tested, Merged, Verified, Accepted, Rejected
/// or Failed. Outcome is the note of the last step.
/// </summary>
public sealed record IntegrationQueueItemResponse(Guid Id, string Status, string? Outcome, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt,
    ChangeSetResponse? ChangeSet);

/// <summary>
/// An entry of the workspace's integration registry. CredentialReference is there only when DevWeave wrote it. Anything else in
/// that field was typed by a person and could be the secret itself.
/// </summary>
public sealed record IntegrationEntryResponse(Guid Id, string Provider, string Scope, string? CredentialReference, string Status,
    IReadOnlyList<string> AllowedMetadataFields, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
