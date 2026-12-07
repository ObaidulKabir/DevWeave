using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Projects;

/// <summary>
/// Lets the person who checked a piece of work approve it as well, or takes that back. Only an Owner of the project decides
/// this, and it is recorded, because it removes the second pair of eyes. What was approved before stays approved.
/// </summary>
public sealed class SetSoloApproval(
    IProjectRepository projects,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IAuditRepository audit,
    IUnitOfWork unitOfWork)
{
    public const string AuditAction = "project.solo-approval.changed";

    public async Task<Project> ExecuteAsync(TenantId tenantId, ProjectId projectId, PrincipalId actorId, bool allowed,
        CancellationToken ct = default)
    {
        var project = await projects.GetByIdAsync(tenantId, projectId, ct);
        var principal = await principals.GetByIdAsync(tenantId, actorId, ct);
        var isOwner = principal is { IsActive: true, Type: PrincipalType.Human } &&
            (await memberships.ListByPrincipalAsync(tenantId, actorId, ct)).Any(member =>
                member.ProjectId == projectId && member.Status == ProjectMembershipStatus.Active && member.Role == ProjectRole.Owner);
        if (project is null || !isOwner)
            throw new NotFoundException($"Project '{projectId}' was not found within tenant '{tenantId}'.");
        if (project.AllowsSoloApproval == allowed)
            return project;

        project.SetSoloApproval(allowed);
        await audit.AddAsync(
            AuditRecord.Record(tenantId, actorId, AuditAction, "Project", projectId.Value.ToString(),
                JsonSerializer.Serialize(new { allowed })), ct);
        await unitOfWork.SaveChangesAsync(ct);
        return project;
    }
}
