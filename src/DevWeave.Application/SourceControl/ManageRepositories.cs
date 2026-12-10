using System.Security.Cryptography;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>A repository and the secret to paste into GitHub. The secret is in this answer and in no other.</summary>
public sealed record ConnectedRepository(RepositoryConnection Connection, string Secret);

/// <summary>
/// Connects a project to its GitHub repositories. Owners and Admins do this, and each step is in the audit log. Every connection is
/// also an entry in the workspace's integration registry, which says what GitHub may tell DevWeave.
/// </summary>
public sealed class ManageRepositories(
    ISourceControlRepository sourceControl,
    IIntegrationRepository integrations,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships,
    IRepositoryReferenceAdapter git,
    ISecretProtector protector,
    IAuditRepository audit,
    IUnitOfWork unitOfWork)
{
    public const int MaxRepositories = 20;

    /// <summary>The longest scope the integration registry keeps. GitHub names are far shorter: 39 for the owner, 100 for the name.</summary>
    private const int MaxScope = 200;

    public async Task<IReadOnlyList<RepositoryConnection>> ListAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureCanReadAsync(principals, memberships, tenantId, projectId, actor, ct, tenantMemberships);
        return (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct)).Where(connection => connection.IsConnected).ToArray();
    }

    /// <summary>Connects a repository, or connects it again. Either way there is a new secret, and an older one stops working.</summary>
    public async Task<ConnectedRepository> ConnectAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, string repository, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureMemberAsync(memberships, tenantId, projectId, actor, reviewerOnly: true, ct, tenantMemberships);
        string name;
        try
        {
            name = git.Normalize(repository);
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("Write the repository as owner/name, for example acme/web-shop, or paste its address on github.com.");
        }

        if (RepositoryConnection.ScopeOf(projectId, name).Length > MaxScope)
            throw new ArgumentException("This name is longer than GitHub allows. Write the repository as owner/name, for example acme/web-shop.");

        var connections = await sourceControl.ListConnectionsAsync(tenantId, projectId, ct);
        var connection = connections.FirstOrDefault(known => string.Equals(known.Repository, name, StringComparison.OrdinalIgnoreCase));
        if (connection is null && connections.Count >= MaxRepositories)
            throw new ConflictException($"A project can have at most {MaxRepositories} repositories.");
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        if (connection is null)
            sourceControl.Add(connection = RepositoryConnection.Connect(tenantId, projectId, name, protector.Protect(secret), actor));
        else
            connection.UseSecret(protector.Protect(secret), actor);
        (await RegistryEntryAsync(connection, ct)).Reconnect(connection.CredentialReference);
        await RecordAsync(connection, actor, "project.repository.connected", ct);
        return new ConnectedRepository(connection, secret);
    }

    /// <summary>
    /// Says what GitHub may tell DevWeave about pull requests besides numbers, states, branches and tests: their titles, and the names of
    /// the files a push changed. What is not given stays as it is.
    /// </summary>
    public async Task<RepositoryConnection> AllowDataAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, RepositoryConnectionId id,
        bool pullRequestTitles, bool? changedPaths = null, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureMemberAsync(memberships, tenantId, projectId, actor, reviewerOnly: true, ct, tenantMemberships);
        var connection = await sourceControl.GetConnectionAsync(tenantId, projectId, id, ct);
        if (connection is not { IsConnected: true })
            throw new NotFoundException("The repository is not connected to this project.");
        connection.AllowData(pullRequestTitles, changedPaths ?? connection.ChangedPaths);
        await RegistryEntryAsync(connection, ct);
        // Titles that were kept while it was allowed are not kept any longer either.
        if (!pullRequestTitles)
            await sourceControl.ForgetTitlesAsync(connection, ct);
        if (!connection.ChangedPaths)
            await sourceControl.ForgetChangedPathsAsync(connection, ct);
        await RecordAsync(connection, actor, "project.repository.allowed_data_changed", ct);
        return connection;
    }

    public async Task DisconnectAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, RepositoryConnectionId id, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureMemberAsync(memberships, tenantId, projectId, actor, reviewerOnly: true, ct, tenantMemberships);
        var connection = await sourceControl.GetConnectionAsync(tenantId, projectId, id, ct);
        if (connection is not { IsConnected: true })
            throw new NotFoundException("The repository is not connected to this project.");
        connection.Disconnect();
        (await RegistryEntryAsync(connection, ct)).Disconnect();
        await RecordAsync(connection, actor, "project.repository.disconnected", ct);
    }

    /// <summary>
    /// The connection's entry in the integration registry, made now if it has none, with the metadata fields the connection allows.
    /// </summary>
    private async Task<Integration> RegistryEntryAsync(RepositoryConnection connection, CancellationToken ct)
    {
        if (connection.IntegrationId is { } listed && await integrations.GetByIdAsync(listed, ct) is { } known && known.TenantId == connection.TenantId)
        {
            known.AllowMetadata(connection.AllowedMetadataFields);
            return known;
        }
        var integration = Integration.Connect(connection.TenantId, RepositoryConnection.Provider, connection.IntegrationScope,
            connection.CredentialReference, connection.AllowedMetadataFields);
        await integrations.AddAsync(integration, ct);
        connection.ListedAs(integration.Id);
        return integration;
    }

    private async Task RecordAsync(RepositoryConnection connection, PrincipalId actor, string action, CancellationToken ct)
    {
        await audit.AddAsync(AuditRecord.Record(connection.TenantId, actor, action, "Project", connection.ProjectId.Value.ToString(),
            JsonSerializer.Serialize(new
            {
                repository = connection.Repository,
                integrationId = connection.IntegrationId?.Value,
                pullRequestTitles = connection.PullRequestTitles,
                changedPaths = connection.ChangedPaths,
            })), ct);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
