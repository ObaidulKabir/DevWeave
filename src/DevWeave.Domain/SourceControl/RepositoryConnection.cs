using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.SourceControl;

public record RepositoryConnectionId(Guid Value)
{
    public static RepositoryConnectionId New() => new(Guid.NewGuid());
}

/// <summary>
/// A GitHub repository that tells a project what happens to its pull requests. GitHub signs each message with a secret that only
/// the two of them know. DevWeave is told names, numbers and results, never code.
/// </summary>
public sealed class RepositoryConnection
{
    public RepositoryConnectionId Id { get; private set; } = default!;
    public TenantId TenantId { get; private set; } = default!;
    public ProjectId ProjectId { get; private set; } = default!;
    /// <summary>The repository as GitHub names it: owner/name.</summary>
    public string Repository { get; private set; } = string.Empty;
    /// <summary>The secret, encrypted. Null once the repository is disconnected.</summary>
    public string? ProtectedSecret { get; private set; }
    public PrincipalId ConnectedBy { get; private set; } = default!;
    public DateTimeOffset ConnectedAt { get; private set; }
    /// <summary>When GitHub last sent a message that was signed with the present secret.</summary>
    public DateTimeOffset? LastHeardAt { get; private set; }
    /// <summary>Its entry in the workspace's integration registry, where every connection to a provider is listed.</summary>
    public IntegrationId? IntegrationId { get; private set; }
    /// <summary>
    /// Whether DevWeave may keep pull request titles and find work by them. People write anything in a title, so it is off until
    /// an Owner or Admin allows it. Without it, only the branch name names work.
    /// </summary>
    public bool PullRequestTitles { get; private set; }

    /// <summary>
    /// Whether DevWeave may keep the names of the files a push changed. Off until an Owner or Admin allows it. What is in the
    /// files is never read, whatever this says.
    /// </summary>
    public bool ChangedPaths { get; private set; }
    /// <summary>When GitHub last told about a push. Null means the webhook probably does not send pushes.</summary>
    public DateTimeOffset? LastPushAt { get; private set; }

    public bool IsConnected => ProtectedSecret is not null;

    /// <summary>How the integration registry names the provider of every GitHub connection.</summary>
    public const string Provider = "github";

    /// <summary>What a message may tell DevWeave and DevWeave keeps, in the names GitHub uses. Titles and file names only when they are allowed.</summary>
    public static IReadOnlyList<string> MetadataFields(bool pullRequestTitles, bool changedPaths = false) =>
    [
        "pull_request.number",
        "pull_request.state",
        "pull_request.head.ref",
        "pull_request.head.sha",
        "pull_request.updated_at",
        "check_run.name",
        "check_run.status",
        "check_run.conclusion",
        "check_run.html_url",
        "status.context",
        "status.state",
        "status.target_url",
        "push.ref",
        "push.after",
        "push.commits.id",
        "push.commits.distinct",
        "repository.pushed_at",
        .. pullRequestTitles ? new[] { "pull_request.title" } : [],
        .. changedPaths ? new[] { "push.commits.added", "push.commits.modified", "push.commits.removed" } : [],
    ];

    /// <summary>The scope of its registry entry: which project hears about which repository.</summary>
    public string IntegrationScope => ScopeOf(ProjectId, Repository);

    public static string ScopeOf(ProjectId projectId, string repository) => $"project:{projectId.Value}/repo:{repository}";

    /// <summary>Where the registry entry's credential is: the encrypted secret on this connection, not in a vault.</summary>
    public string CredentialReference => $"repository-connection:{Id.Value}";

    public IReadOnlyList<string> AllowedMetadataFields => MetadataFields(PullRequestTitles, ChangedPaths);

    private RepositoryConnection() { }

    public static RepositoryConnection Connect(TenantId tenantId, ProjectId projectId, string repository, string protectedSecret, PrincipalId actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        var connection = new RepositoryConnection { Id = RepositoryConnectionId.New(), TenantId = tenantId, ProjectId = projectId, Repository = repository };
        connection.UseSecret(protectedSecret, actor);
        return connection;
    }

    /// <summary>Starts over with a new secret, also after the repository was disconnected. Messages signed with the old one no longer count.</summary>
    public void UseSecret(string protectedSecret, PrincipalId actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedSecret);
        ProtectedSecret = protectedSecret;
        ConnectedBy = actor;
        ConnectedAt = DateTimeOffset.UtcNow;
        LastHeardAt = null;
        LastPushAt = null;
    }

    /// <summary>Stops listening. What GitHub said before stays.</summary>
    public void Disconnect() => ProtectedSecret = null;

    public void ListedAs(IntegrationId integrationId) => IntegrationId = integrationId;

    public void AllowData(bool pullRequestTitles, bool changedPaths)
    {
        PullRequestTitles = pullRequestTitles;
        ChangedPaths = changedPaths;
    }

    public void Heard(DateTimeOffset at) => LastHeardAt = at;

    public void HeardPush(DateTimeOffset at) => LastPushAt = at;
}
