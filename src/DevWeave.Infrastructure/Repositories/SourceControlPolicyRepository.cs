using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

internal sealed class SourceControlPolicyRepository(DevWeaveDbContext db) : ISourceControlPolicyRepository
{
    public Task<SourceControlPolicy?> GetCurrentAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
        Versions(tenantId, projectId).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<SourceControlPolicy>> ListAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default) =>
        await Versions(tenantId, projectId).Take(limit).ToListAsync(ct);

    public void Add(SourceControlPolicy policy) => db.SourceControlPolicies.Add(policy);

    private IQueryable<SourceControlPolicy> Versions(TenantId tenantId, ProjectId projectId) =>
        db.SourceControlPolicies.AsNoTracking()
            .Where(policy => policy.TenantId == tenantId && policy.ProjectId == projectId)
            .OrderByDescending(policy => policy.Version);
}
