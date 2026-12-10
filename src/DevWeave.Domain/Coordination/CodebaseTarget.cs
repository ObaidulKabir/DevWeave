using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Coordination;

public enum CodebaseTargetState
{
    Accepted = 1,
    /// <summary>No campaign can start from it and agents are not shown it. Campaigns already pinned to it are not affected.</summary>
    Retired = 2,
}

/// <summary>
/// Defines a specific repository and branch where changes are intended to be applied (SRS MCP-035).
/// What it points at never changes; an Owner or Admin can retire it, or make it the primary one of its repository.
/// </summary>
public sealed class CodebaseTarget
{
    public CodebaseTargetId Id { get; }
    public TenantId TenantId { get; }
    public ProjectId ProjectId { get; }
    public string Provider { get; }
    public string RepositoryId { get; }
    public string TargetBranch { get; }
    public string BaseCommitSha { get; }
    public DateTimeOffset CreatedAt { get; }
    public CodebaseTargetState State { get; private set; } = CodebaseTargetState.Accepted;
    /// <summary>The pointer to start from when a repository has several, one for each commit somebody registered.</summary>
    public bool IsPrimary { get; private set; }
    public DateTimeOffset? RetiredAt { get; private set; }
    public PrincipalId? RetiredBy { get; private set; }

    public bool IsRetired => State == CodebaseTargetState.Retired;

    private CodebaseTarget(
        CodebaseTargetId id,
        TenantId tenantId,
        ProjectId projectId,
        string provider,
        string repositoryId,
        string targetBranch,
        string baseCommitSha,
        DateTimeOffset createdAt)
    {
        Id = id;
        TenantId = tenantId;
        ProjectId = projectId;
        Provider = provider;
        RepositoryId = repositoryId;
        TargetBranch = targetBranch;
        BaseCommitSha = baseCommitSha;
        CreatedAt = createdAt;
    }

    public static CodebaseTarget Register(
        TenantId tenantId,
        ProjectId projectId,
        string provider,
        string repositoryId,
        string targetBranch,
        string baseCommitSha)
    {
        return new CodebaseTarget(
            CodebaseTargetId.New(),
            tenantId,
            projectId,
            provider,
            repositoryId,
            targetBranch,
            baseCommitSha,
            DateTimeOffset.UtcNow);
    }

    /// <summary>GitHub does not tell Acme/Shop and acme/shop apart, so neither does this.</summary>
    public bool IsSameRepositoryAs(string provider, string repositoryId) =>
        string.Equals(Provider, provider, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(RepositoryId, repositoryId, StringComparison.OrdinalIgnoreCase);

    public void Retire(PrincipalId actor)
    {
        if (IsRetired)
            return;
        State = CodebaseTargetState.Retired;
        IsPrimary = false;
        RetiredAt = DateTimeOffset.UtcNow;
        RetiredBy = actor;
    }

    public void Restore()
    {
        State = CodebaseTargetState.Accepted;
        RetiredAt = null;
        RetiredBy = null;
    }

    public void MakePrimary()
    {
        if (IsRetired)
            throw new InvalidOperationException("A retired repository pointer cannot be the primary one. Restore it first.");
        IsPrimary = true;
    }

    public void StopBeingPrimary() => IsPrimary = false;
}
