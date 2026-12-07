using System.Security.Cryptography;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>A repository and the secret to paste into GitHub. The secret is in this answer and in no other.</summary>
public sealed record ConnectedRepository(RepositoryConnection Connection, string Secret);

/// <summary>Connects a project to its GitHub repositories. Owners and Admins do this, and each step is in the audit log.</summary>
public sealed class ManageRepositories(
    ISourceControlRepository sourceControl,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships,
    IRepositoryReferenceAdapter git,
    ISecretProtector protector,
    IAuditRepository audit,
    IUnitOfWork unitOfWork)
{
    public const int MaxRepositories = 20;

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

        var connections = await sourceControl.ListConnectionsAsync(tenantId, projectId, ct);
        var connection = connections.FirstOrDefault(known => string.Equals(known.Repository, name, StringComparison.OrdinalIgnoreCase));
        if (connection is null && connections.Count >= MaxRepositories)
            throw new ConflictException($"A project can have at most {MaxRepositories} repositories.");
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        if (connection is null)
            sourceControl.Add(connection = RepositoryConnection.Connect(tenantId, projectId, name, protector.Protect(secret), actor));
        else
            connection.UseSecret(protector.Protect(secret), actor);
        await RecordAsync(connection, actor, "project.repository.connected", ct);
        return new ConnectedRepository(connection, secret);
    }

    public async Task DisconnectAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, RepositoryConnectionId id, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureMemberAsync(memberships, tenantId, projectId, actor, reviewerOnly: true, ct, tenantMemberships);
        var connection = await sourceControl.GetConnectionAsync(tenantId, projectId, id, ct);
        if (connection is not { IsConnected: true })
            throw new NotFoundException("The repository is not connected to this project.");
        connection.Disconnect();
        await RecordAsync(connection, actor, "project.repository.disconnected", ct);
    }

    private async Task RecordAsync(RepositoryConnection connection, PrincipalId actor, string action, CancellationToken ct)
    {
        await audit.AddAsync(AuditRecord.Record(connection.TenantId, actor, action, "Project", connection.ProjectId.Value.ToString(),
            JsonSerializer.Serialize(new { repository = connection.Repository })), ct);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
