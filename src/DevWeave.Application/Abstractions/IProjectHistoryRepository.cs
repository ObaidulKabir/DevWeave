using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Abstractions;

/// <summary>What was recorded about one project, newest first.</summary>
public interface IProjectHistoryRepository
{
    Task<IReadOnlyList<AuditRecord>> ListRecordsAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default);

    Task<IReadOnlyList<WorkItemTransition>> ListWorkAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default);
}
