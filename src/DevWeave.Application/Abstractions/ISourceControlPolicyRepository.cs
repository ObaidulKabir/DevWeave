using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.Abstractions;

/// <summary>The versions of each project's source-control rules. Versions are added and never changed.</summary>
public interface ISourceControlPolicyRepository
{
    Task<SourceControlPolicy?> GetCurrentAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);
    /// <summary>The newest first.</summary>
    Task<IReadOnlyList<SourceControlPolicy>> ListAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default);
    void Add(SourceControlPolicy policy);
}
