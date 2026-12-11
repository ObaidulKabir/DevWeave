namespace DevWeave.Contracts.SourceControl.V1;

/// <summary>
/// A project's rules for how agents use GitHub. Version is 0 when nobody ever set one; then every control is Off and the rest is
/// null.
/// </summary>
public sealed record SourceControlRulesResponse(int Version, IReadOnlyList<AgentControlResponse> Controls,
    IReadOnlyList<SourceControlRulesVersionResponse> History);

/// <summary>
/// One control. Modes lists what it can be set to today: Off, Watch or Enforce. Needs says what is missing for the others.
/// </summary>
public sealed record AgentControlResponse(string Control, string Name, string Says, string Mode, IReadOnlyList<string> Modes, string? Needs);

/// <summary>An earlier or the present version, the newest first. Modes lists the controls that were not Off.</summary>
public sealed record SourceControlRulesVersionResponse(int Version, IReadOnlyDictionary<string, string> Modes, Guid ChangedBy,
    DateTimeOffset ChangedAt, string Reason);

/// <summary>
/// Changes the named controls and leaves the others. ExpectedVersion is the version the person was looking at, 0 for none.
/// </summary>
public sealed record ChangeSourceControlRulesRequest(int ExpectedVersion, IReadOnlyDictionary<string, string> Modes, string Reason);

/// <summary>The repository as owner/name, or its address on github.com.</summary>
public sealed record ConnectRepositoryRequest(string Repository);

/// <summary>
/// A connected repository. Path is where GitHub sends its messages, after the server's own address. PullRequestTitles says whether
/// DevWeave may keep pull request titles and find work by them; without it only the branch name counts. ChangedPaths says whether it
/// may keep the names of the files a push changed. LastPushAt is null until GitHub told about a push.
/// </summary>
public sealed record RepositoryResponse(Guid Id, string Repository, string Path, DateTimeOffset ConnectedAt, DateTimeOffset? LastHeardAt,
    bool PullRequestTitles, bool ChangedPaths, DateTimeOffset? LastPushAt);

/// <summary>
/// What GitHub may tell DevWeave besides numbers, states, branch names, commit ids and tests. Without ChangedPaths, that stays as it is.
/// </summary>
public sealed record AllowedRepositoryDataRequest(bool PullRequestTitles, bool? ChangedPaths = null);

/// <summary>
/// Something DevWeave noticed about a push while a rule was on. Outcome is Flagged, Unknown when DevWeave could not tell, or Blocked.
/// The agent is the one that holds or held the lease; GitHub does not say whether it was the one who pushed.
/// </summary>
public sealed record SourceControlFindingResponse(Guid Id, string Control, string ControlName, string Mode, string Outcome, string Says,
    string Repository, string Branch, string CommitSha, string CommitUrl, Guid? WorkPackageId, string? PackageKey, Guid? AgentId, DateTimeOffset SeenAt);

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
/// wrote can be turned into one. Origin is Agent, or GitHub when DevWeave recorded what was pushed itself. OnGitHub says about an
/// agent's report: Confirmed when GitHub told about the same commit, NotSeen when it should have by now, and null when DevWeave did
/// not compare them.
/// </summary>
public sealed record ChangeSetResponse(Guid Id, Guid WorkPackageId, string? PackageKey, string? PackageObjective, Guid? CampaignId,
    IReadOnlyList<Guid> WorkItemIds, string? Provider, string? RepositoryId, string? TargetBranch, string CommitSha, string? CommitUrl,
    string ProviderRef, string? PullRequestUrl, IReadOnlyList<string> ChangedPaths, DateTimeOffset RecordedAt, string Origin, string? OnGitHub);

/// <summary>
/// A change set somebody asked to integrate. Status is Queued, Processing, Reviewed, Tested, Merged, Verified, Accepted, Rejected
/// or Failed. Outcome is the note of the last step. OnGitHub is what GitHub says about the pull request with this commit, which is
/// another fact than what people recorded. Null when GitHub told about none.
/// </summary>
public sealed record IntegrationQueueItemResponse(Guid Id, string Status, string? Outcome, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt,
    ChangeSetResponse? ChangeSet, IntegrationOnGitHubResponse? OnGitHub = null);

/// <summary>State is Open, Draft, Merged or Closed. ChangedAt is when the pull request last changed, by GitHub's clock.</summary>
public sealed record IntegrationOnGitHubResponse(int Number, string Url, string State, DateTimeOffset ChangedAt);

/// <summary>
/// An open pull request from the branch of a lease, and what DevWeave asks for before it is merged. Ready means that everything is
/// there. GitHub does not wait for it.
/// </summary>
public sealed record MergeReadinessResponse(string Repository, int Number, string Url, string Branch, string HeadSha, Guid WorkPackageId, string Objective,
    bool Draft, bool Ready, IReadOnlyList<MergeAskResponse> Asks);

/// <summary>Ask is OnPlan, Reported, Accepted or KeepsToRules. The last one is there only when a rule about pushes is on.</summary>
public sealed record MergeAskResponse(string Ask, bool Met, string Says);

/// <summary>
/// An entry of the workspace's integration registry. CredentialReference is there only when DevWeave wrote it. Anything else in
/// that field was typed by a person and could be the secret itself.
/// </summary>
public sealed record IntegrationEntryResponse(Guid Id, string Provider, string Scope, string? CredentialReference, string Status,
    IReadOnlyList<string> AllowedMetadataFields, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
