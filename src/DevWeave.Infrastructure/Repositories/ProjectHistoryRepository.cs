using DevWeave.Application.Abstractions;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

public sealed class ProjectHistoryRepository(DevWeaveDbContext context) : IProjectHistoryRepository
{
    /// <summary>
    /// The audit log is kept per workspace, and a record says in its metadata which project it is about. The index
    /// IX_audit_logs_project serves this query.
    /// </summary>
    public async Task<IReadOnlyList<AuditRecord>> ListRecordsAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default)
    {
        var project = projectId.Value.ToString();
        return await context.AuditLogs.FromSqlInterpolated($"""
                SELECT * FROM audit_logs
                WHERE "TenantId" = {tenantId.Value}
                  AND ("MetadataJson" ->> 'projectId' = {project} OR ("ResourceType" = 'Project' AND "ResourceId" = {project}))
                ORDER BY "OccurredAt" DESC
                LIMIT {limit}
                """)
            .AsNoTracking()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<WorkItemTransition>> ListWorkAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default) =>
        await context.WorkItemTransitions
            .Where(step => step.TenantId == tenantId && step.ProjectId == projectId)
            .OrderByDescending(step => step.RecordedAt)
            .Take(limit)
            .AsNoTracking()
            .ToListAsync(ct);
}
