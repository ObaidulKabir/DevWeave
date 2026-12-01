using DevWeave.Application.Abstractions;
using DevWeave.Application.Security;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Projects;

public sealed class ListProjectsForTenant
{
    private readonly IProjectRepository _projects;
    private readonly IProjectMembershipRepository? _projectMemberships;
    private readonly IMembershipRepository? _tenantMemberships;
    private readonly ISupportAccessGrantRepository? _supportGrants;

    public ListProjectsForTenant(
        IProjectRepository projects,
        IProjectMembershipRepository? projectMemberships = null,
        IMembershipRepository? tenantMemberships = null,
        ISupportAccessGrantRepository? supportGrants = null)
    {
        _projects = projects;
        _projectMemberships = projectMemberships;
        _tenantMemberships = tenantMemberships;
        _supportGrants = supportGrants;
    }

    public Task<IReadOnlyList<Project>> ExecuteAsync(TenantId tenantId, CancellationToken ct = default) =>
        _projects.ListByTenantAsync(tenantId, ct);

    /// <summary>
    /// Lists one tenant. A platform administrator sees every project in that tenant only while an
    /// active support grant exists (TEN-009). The claim alone is not standing access, and this
    /// method never reads another tenant.
    /// </summary>
    public async Task<IReadOnlyList<Project>> ExecuteAsync(
        TenantId tenantId,
        PrincipalId principalId,
        bool platformAdmin,
        CancellationToken ct = default)
    {
        if (platformAdmin && await HasActiveSupportGrantAsync(tenantId, principalId, ct))
            return await _projects.ListByTenantAsync(tenantId, ct);

        return await ExecuteAsync(tenantId, principalId, ct);
    }

    public async Task<IReadOnlyList<Project>> ExecuteAsync(
        TenantId tenantId,
        PrincipalId principalId,
        CancellationToken ct = default)
    {
        var projects = await _projects.ListByTenantAsync(tenantId, ct);
        if (principalId.Value == Guid.Empty)
            return projects;

        if (_tenantMemberships is not null &&
            await TenantProjectAccess.IsTenantAdministratorAsync(_tenantMemberships, tenantId, principalId, ct))
            return projects;

        if (_projectMemberships is null)
            return projects;

        var memberships = await _projectMemberships.ListByPrincipalAsync(tenantId, principalId, ct);
        var visibleProjectIds = memberships
            .Where(m => m.Status == ProjectMembershipStatus.Active)
            .Select(m => m.ProjectId)
            .ToHashSet();

        return projects
            .Where(project => project.CreatedBy == principalId || visibleProjectIds.Contains(project.Id))
            .ToList();
    }

    private async Task<bool> HasActiveSupportGrantAsync(
        TenantId tenantId,
        PrincipalId principalId,
        CancellationToken ct)
    {
        if (_supportGrants is null)
            return false;

        var grant = await _supportGrants.GetActiveAsync(tenantId, principalId, DateTimeOffset.UtcNow, ct);
        return grant is not null;
    }
}
