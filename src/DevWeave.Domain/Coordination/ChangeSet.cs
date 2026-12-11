using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Coordination;

public enum ChangeSetOrigin
{
    /// <summary>An agent reported it.</summary>
    Agent = 1,
    /// <summary>GitHub said that it was pushed to the branch of a lease.</summary>
    GitHub = 2,
}

/// <summary>
/// A record of a specific commit or change set applied to a codebase target 
/// within the context of a work package (SRS MCP-035).
/// </summary>
public sealed class ChangeSet
{
    public ChangeSetId Id { get; }
    public TenantId TenantId { get; }
    public ProjectId ProjectId { get; }
    public WorkPackageId WorkPackageId { get; }
    public CodebaseTargetId CodebaseTargetId { get; }
    public string ProviderRef { get; }
    public string CommitSha { get; }
    public IReadOnlyList<string> ChangedPathMetadata { get; }
    public DateTimeOffset RecordedAt { get; }
    public ChangeSetOrigin Origin { get; private set; } = ChangeSetOrigin.Agent;
    /// <summary>When GitHub said that the commit an agent reported was pushed to the branch of the lease. Null when it did not.</summary>
    public DateTimeOffset? SeenOnGitHubAt { get; private set; }

    private ChangeSet(
        ChangeSetId id,
        TenantId tenantId,
        ProjectId projectId,
        WorkPackageId workPackageId,
        CodebaseTargetId codebaseTargetId,
        string providerRef,
        string commitSha,
        IReadOnlyList<string> changedPathMetadata,
        DateTimeOffset recordedAt)
    {
        Id = id;
        TenantId = tenantId;
        ProjectId = projectId;
        WorkPackageId = workPackageId;
        CodebaseTargetId = codebaseTargetId;
        ProviderRef = providerRef;
        CommitSha = commitSha;
        ChangedPathMetadata = changedPathMetadata;
        RecordedAt = recordedAt;
    }

    public static ChangeSet Record(
        TenantId tenantId,
        ProjectId projectId,
        WorkPackageId workPackageId,
        CodebaseTargetId codebaseTargetId,
        string providerRef,
        string commitSha,
        IReadOnlyList<string> changedPathMetadata)
    {
        return new ChangeSet(
            ChangeSetId.New(),
            tenantId,
            projectId,
            workPackageId,
            codebaseTargetId,
            providerRef,
            commitSha,
            changedPathMetadata,
            DateTimeOffset.UtcNow);
    }

    /// <summary>What was pushed to the branch of a lease, in GitHub's words instead of the agent's (ADR-003, control E).</summary>
    public static ChangeSet FromGitHub(TenantId tenantId, ProjectId projectId, WorkPackageId workPackageId, CodebaseTargetId codebaseTargetId,
        string branch, string commitSha, IReadOnlyList<string> changedPaths, DateTimeOffset pushedAt)
    {
        var reference = $"github:branch/{branch}";
        return new ChangeSet(ChangeSetId.New(), tenantId, projectId, workPackageId, codebaseTargetId,
            reference.Length <= 255 ? reference : reference[..255], commitSha, changedPaths, DateTimeOffset.UtcNow)
        {
            Origin = ChangeSetOrigin.GitHub,
            SeenOnGitHubAt = pushedAt,
        };
    }

    /// <summary>Agents often report the first characters of a commit's id. Fewer than seven could be any commit.</summary>
    public bool IsCommit(string sha) =>
        CommitSha.Trim() is { Length: >= 7 } own && sha.StartsWith(own, StringComparison.OrdinalIgnoreCase);

    public void SeenOnGitHub(DateTimeOffset at) => SeenOnGitHubAt ??= at;
}
