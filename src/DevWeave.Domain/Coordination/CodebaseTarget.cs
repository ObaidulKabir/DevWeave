using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Domain.Coordination;

public enum CodebaseTargetState
{
    Accepted = 1,
    /// <summary>No campaign can start from it and agents are not shown it. Campaigns already pinned to it are not affected.</summary>
    Retired = 2,
    /// <summary>An agent added it, and an Owner or Admin has not accepted it yet. No campaign can start from it.</summary>
    Proposed = 3,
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

    /// <summary>The agent that added it. Null when a person did, and for pointers from before DevWeave kept this.</summary>
    public PrincipalId? AddedByAgent { get; private set; }
    /// <summary>The project watches what agents add, and nobody said yet that this one is fine.</summary>
    public bool NeedsLook { get; private set; }

    public bool IsRetired => State == CodebaseTargetState.Retired;
    public bool IsProposed => State == CodebaseTargetState.Proposed;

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

    /// <summary>Notes which agent added it and what the project does with that (ADR-003, control I).</summary>
    public void AddedBy(PrincipalId agent, ControlMode mode)
    {
        AddedByAgent = agent;
        NeedsLook = mode == ControlMode.Watch;
        if (mode == ControlMode.Enforce)
            State = CodebaseTargetState.Proposed;
    }

    /// <summary>An Owner or Admin says it is fine.</summary>
    public void Accept()
    {
        if (IsRetired)
            throw new InvalidOperationException("This repository pointer is retired. Restore it instead.");
        State = CodebaseTargetState.Accepted;
        NeedsLook = false;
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
        NeedsLook = false;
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
        if (IsProposed)
            throw new InvalidOperationException("This repository pointer cannot be the primary one before it is accepted.");
        IsPrimary = true;
    }

    public void StopBeingPrimary() => IsPrimary = false;
}
