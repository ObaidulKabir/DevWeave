using DevWeave.Domain.Identity;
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

    public bool IsConnected => ProtectedSecret is not null;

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
    }

    /// <summary>Stops listening. What GitHub said before stays.</summary>
    public void Disconnect() => ProtectedSecret = null;

    public void Heard(DateTimeOffset at) => LastHeardAt = at;
}
