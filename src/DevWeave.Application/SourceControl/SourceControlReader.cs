using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Application.Security;
using DevWeave.Contracts.SourceControl.V1;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// Lists for the Source control page: reported change sets, the integration queue, the project's references and its entries in the
/// integration registry. The first two sit behind the coordination routes, which check the caller. The other two check it here.
/// </summary>
public sealed class SourceControlReader(
    ICoordinationRepository coordination,
    IProjectReferenceRepository references,
    IIntegrationRepository integrations,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships)
{
    /// <summary>The newest ones are what people look for, and a long project has thousands.</summary>
    public const int MaxRows = 200;

    public async Task<IReadOnlyList<ChangeSetResponse>> ListChangeSetsAsync(TenantId tenantId, ProjectId projectId, WorkPackageId? workPackageId,
        CancellationToken ct = default)
    {
        var changeSets = await coordination.ListChangeSetsByProjectAsync(tenantId, projectId, workPackageId, MaxRows, ct);
        return (await DescribeAsync(tenantId, projectId, changeSets, ct)).ToArray();
    }

    public async Task<IReadOnlyList<IntegrationQueueItemResponse>> ListQueueAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        var items = await coordination.ListQueueItemsByProjectAsync(tenantId, projectId, MaxRows, ct);
        var changeSets = await coordination.ListChangeSetsByIdsAsync(tenantId, projectId, items.Select(item => item.ChangeSetId).Distinct().ToArray(), ct);
        var described = (await DescribeAsync(tenantId, projectId, changeSets, ct)).ToDictionary(changeSet => changeSet.Id);
        return items.Select(item => new IntegrationQueueItemResponse(item.Id.Value, item.Status.ToString(), item.Outcome, item.CreatedAt, item.DecidedAt,
            described.GetValueOrDefault(item.ChangeSetId.Value))).ToArray();
    }

    public async Task<IReadOnlyList<ProjectReference>> ListReferencesAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureCanReadAsync(principals, memberships, tenantId, projectId, actor, ct, tenantMemberships);
        return await references.ListByProjectAsync(tenantId, projectId, ct);
    }

    /// <summary>The registry belongs to the whole workspace, so only its Owners and Admins read it, also when they ask about one project.</summary>
    public async Task<IReadOnlyList<IntegrationEntryResponse>> ListIntegrationsAsync(TenantId tenantId, ProjectId? projectId, PrincipalId actor,
        CancellationToken ct = default)
    {
        if (!await TenantProjectAccess.IsTenantAdministratorAsync(tenantMemberships, tenantId, actor, ct))
            throw new NotFoundException("The integration registry was not found.");
        const string ownReference = "repository-connection:";
        return (await integrations.ListByTenantAsync(tenantId, ct))
            .Where(entry => projectId is null || entry.Scope.StartsWith($"project:{projectId.Value}/", StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => entry.Scope, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new IntegrationEntryResponse(entry.Id.Value, entry.Provider, entry.Scope,
                entry.CredentialRef.StartsWith(ownReference, StringComparison.Ordinal) && Guid.TryParse(entry.CredentialRef[ownReference.Length..], out _)
                    ? entry.CredentialRef : null,
                entry.Status.ToString(), entry.AllowedMetadataFields, entry.CreatedAt, entry.UpdatedAt))
            .ToArray();
    }

    private async Task<IEnumerable<ChangeSetResponse>> DescribeAsync(TenantId tenantId, ProjectId projectId, IReadOnlyList<ChangeSet> changeSets, CancellationToken ct)
    {
        // An agent can name any pointer in a change set. Only one of this project says where the commit is.
        var pointers = (await coordination.ListCodebaseTargetsByProjectAsync(tenantId, projectId, ct)).ToDictionary(pointer => pointer.Id);
        var packages = (await coordination.ListWorkPackagesByIdsAsync(tenantId, projectId, changeSets.Select(changeSet => changeSet.WorkPackageId).Distinct().ToArray(), ct))
            .ToDictionary(package => package.Id);
        return changeSets.Select(changeSet =>
        {
            var pointer = pointers.GetValueOrDefault(changeSet.CodebaseTargetId);
            var package = packages.GetValueOrDefault(changeSet.WorkPackageId);
            return new ChangeSetResponse(changeSet.Id.Value, changeSet.WorkPackageId.Value, package?.Key, package?.Objective, package?.CampaignId.Value,
                package?.ScopeWorkItemIds ?? [], pointer?.Provider, pointer?.RepositoryId, pointer?.TargetBranch, changeSet.CommitSha,
                GitHubLinks.Commit(pointer?.Provider, pointer?.RepositoryId, changeSet.CommitSha), changeSet.ProviderRef,
                GitHubLinks.PullRequest(pointer?.Provider, pointer?.RepositoryId, changeSet.ProviderRef), changeSet.ChangedPathMetadata, changeSet.RecordedAt);
        });
    }
}
