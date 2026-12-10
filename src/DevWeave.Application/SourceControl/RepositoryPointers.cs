using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// What an Owner or Admin does with the repository pointers that agents and people registered: accept one an agent added, or decline
/// it, which retires it, retire one nobody should start from any more, bring it back, and say which one of a repository is the primary one. Each change is in the audit log. Campaigns keep
/// the commit they were pinned to, whatever happens here.
/// </summary>
public sealed class RepositoryPointers(
    ICoordinationRepository coordination,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships,
    IAuditRepository audit,
    ITransactionRunner transactions,
    IUnitOfWork unitOfWork)
{
    /// <summary>For one that waits, and for one that is only marked because the project watches what agents add.</summary>
    public Task<CodebaseTargetView> AcceptAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CodebaseTargetId id, CancellationToken ct = default) =>
        ChangeAsync(tenantId, projectId, actor, id, "project.codebase_target.accepted", async (pointer, token) =>
        {
            if (pointer.IsRetired)
                throw new ConflictException("This repository pointer is retired. Restore it instead.");
            pointer.Accept();
            // As when a person adds it: the first usable one of a repository is its primary one.
            var known = await coordination.ListCodebaseTargetsByProjectAsync(tenantId, projectId, token);
            if (!known.Any(other => other.IsPrimary && other.IsSameRepositoryAs(pointer.Provider, pointer.RepositoryId)))
                pointer.MakePrimary();
        }, ct);

    public Task<CodebaseTargetView> RetireAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CodebaseTargetId id, CancellationToken ct = default) =>
        ChangeAsync(tenantId, projectId, actor, id, "project.codebase_target.retired", (pointer, _) =>
        {
            pointer.Retire(actor);
            return Task.CompletedTask;
        }, ct);

    public Task<CodebaseTargetView> RestoreAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CodebaseTargetId id, CancellationToken ct = default) =>
        ChangeAsync(tenantId, projectId, actor, id, "project.codebase_target.restored", (pointer, _) =>
        {
            pointer.Restore();
            return Task.CompletedTask;
        }, ct);

    public Task<CodebaseTargetView> MakePrimaryAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CodebaseTargetId id, CancellationToken ct = default) =>
        ChangeAsync(tenantId, projectId, actor, id, "project.codebase_target.made_primary", async (pointer, token) =>
        {
            if (pointer.IsRetired)
                throw new ConflictException("This repository pointer is retired. Restore it before you make it the primary one.");
            if (pointer.IsProposed)
                throw new ConflictException("Accept this repository pointer before you make it the primary one.");
            foreach (var other in await coordination.ListCodebaseTargetsByProjectAsync(tenantId, projectId, token))
                if (other.IsPrimary && other.Id != pointer.Id && other.IsSameRepositoryAs(pointer.Provider, pointer.RepositoryId))
                    other.StopBeingPrimary();
            // There can be only one at any moment, so the old one steps down before the new one takes over.
            await unitOfWork.SaveChangesAsync(token);
            pointer.MakePrimary();
        }, ct);

    private async Task<CodebaseTargetView> ChangeAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CodebaseTargetId id, string action,
        Func<CodebaseTarget, CancellationToken, Task> change, CancellationToken ct)
    {
        await ProjectWorkAuthorization.EnsureMemberAsync(memberships, tenantId, projectId, actor, reviewerOnly: true, ct, tenantMemberships);
        var pointer = await coordination.GetCodebaseTargetByIdAsync(tenantId, id, ct);
        if (pointer is null || pointer.ProjectId != projectId)
            throw new NotFoundException("The repository pointer was not found in this project.");
        await transactions.ExecuteAsync(async token =>
        {
            await change(pointer, token);
            await audit.AddAsync(AuditRecord.Record(tenantId, actor, action, "CodebaseTarget", pointer.Id.Value.ToString(), JsonSerializer.Serialize(new
            {
                projectId = projectId.Value,
                provider = pointer.Provider,
                repositoryId = pointer.RepositoryId,
                targetBranch = pointer.TargetBranch,
                baseCommitSha = pointer.BaseCommitSha,
            })), token);
            await unitOfWork.SaveChangesAsync(token);
        }, ct);
        return View(pointer);
    }

    public static CodebaseTargetView View(CodebaseTarget target) => new(
        target.Id.Value,
        target.Provider,
        target.RepositoryId,
        target.TargetBranch,
        target.BaseCommitSha,
        $"{target.Provider}:{target.RepositoryId}@{target.TargetBranch}#{target.BaseCommitSha}",
        GitHubLinks.Repository(target.Provider, target.RepositoryId),
        target.CreatedAt,
        target.State.ToString(),
        target.IsPrimary,
        target.RetiredAt,
        target.AddedByAgent?.Value,
        target.NeedsLook);
}
