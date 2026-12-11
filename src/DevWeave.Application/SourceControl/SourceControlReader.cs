using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Application.Security;
using DevWeave.Contracts.SourceControl.V1;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// Lists for the Source control page: reported change sets, the integration queue, the project's references and its entries in the
/// integration registry. The first two sit behind the coordination routes, which check the caller. The other two check it here.
/// </summary>
public sealed class SourceControlReader(
    ICoordinationRepository coordination,
    ISourceControlRepository sourceControl,
    ISourceControlPolicyRepository policies,
    IProjectReferenceRepository references,
    IIntegrationRepository integrations,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships)
{
    /// <summary>The newest ones are what people look for, and a long project has thousands.</summary>
    public const int MaxRows = 200;
    /// <summary>GitHub tells about a push within seconds. After this long it probably will not any more.</summary>
    private static readonly TimeSpan GitHubTakes = TimeSpan.FromMinutes(5);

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
        var commits = changeSets.ToDictionary(changeSet => changeSet.Id);
        var pulls = items.Count == 0 ? [] : await sourceControl.ListPullRequestsAsync(tenantId, projectId, MaxRows, ct);
        var repositories = pulls.Count == 0 ? [] : (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct)).ToDictionary(connection => connection.Id, connection => connection.Repository);
        return items.Select(item => new IntegrationQueueItemResponse(item.Id.Value, item.Status.ToString(), item.Outcome, item.CreatedAt, item.DecidedAt,
            described.GetValueOrDefault(item.ChangeSetId.Value), OnGitHub(item))).ToArray();

        // The same commit can be in a pull request that was closed and in one that was merged. What was merged counts most.
        IntegrationOnGitHubResponse? OnGitHub(IntegrationQueueItem item)
        {
            if (!commits.TryGetValue(item.ChangeSetId, out var changeSet))
                return null;
            var repository = described.GetValueOrDefault(item.ChangeSetId.Value)?.RepositoryId;
            return pulls.Where(pull => changeSet.IsCommit(pull.HeadSha) && string.Equals(repositories[pull.ConnectionId], repository, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(pull => pull.State == PullRequestState.Merged).ThenByDescending(pull => pull.UpdatedAt)
                .Select(pull => new IntegrationOnGitHubResponse(pull.Number, $"https://github.com/{repositories[pull.ConnectionId]}/pull/{pull.Number}", pull.State.ToString(), pull.UpdatedAt))
                .FirstOrDefault();
        }
    }

    /// <summary>What DevWeave noticed about pushes, the newest first.</summary>
    public async Task<IReadOnlyList<SourceControlFindingResponse>> ListFindingsAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureCanReadAsync(principals, memberships, tenantId, projectId, actor, ct, tenantMemberships);
        var findings = await sourceControl.ListFindingsAsync(tenantId, projectId, null, MaxRows, ct);
        var names = (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct)).ToDictionary(connection => connection.Id, connection => connection.Repository);
        var packages = (await coordination.ListWorkPackagesByIdsAsync(tenantId, projectId, findings.Select(finding => finding.WorkPackageId).OfType<WorkPackageId>().Distinct().ToArray(), ct))
            .ToDictionary(package => package.Id, package => package.Key);
        return findings.Select(finding => new SourceControlFindingResponse(finding.Id, finding.Control.ToString(), AgentControls.Of(finding.Control).Name, finding.Mode.ToString(),
            finding.Outcome.ToString(), finding.Says, names[finding.ConnectionId], finding.Branch, finding.CommitSha,
            $"https://github.com/{names[finding.ConnectionId]}/commit/{finding.CommitSha}", finding.WorkPackageId?.Value,
            finding.WorkPackageId is { } package ? packages.GetValueOrDefault(package) : null, finding.AgentId?.Value, finding.SeenAt)).ToArray();
    }

    /// <summary>Since when DevWeave takes change sets from GitHub without a break, or null when it does not.</summary>
    private async Task<DateTimeOffset?> ComparesSinceAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct) =>
        (await policies.ListAsync(tenantId, projectId, SourceControlRules.MaxHistory, ct))
            .TakeWhile(version => version.ModeOf(AgentControl.ChangeSetsFromGitHub) != ControlMode.Off).LastOrDefault()?.ChangedAt;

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
        var since = await ComparesSinceAsync(tenantId, projectId, ct);
        // Where the webhook does not send pushes, a commit that was not seen says nothing about the agent.
        var telling = since is null ? [] : (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct))
            .Where(connection => connection is { IsConnected: true, LastPushAt: not null }).Select(connection => connection.Repository).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return changeSets.Select(changeSet =>
        {
            var pointer = pointers.GetValueOrDefault(changeSet.CodebaseTargetId);
            var package = packages.GetValueOrDefault(changeSet.WorkPackageId);
            return new ChangeSetResponse(changeSet.Id.Value, changeSet.WorkPackageId.Value, package?.Key, package?.Objective, package?.CampaignId.Value,
                package?.ScopeWorkItemIds ?? [], pointer?.Provider, pointer?.RepositoryId, pointer?.TargetBranch, changeSet.CommitSha,
                GitHubLinks.Commit(pointer?.Provider, pointer?.RepositoryId, changeSet.CommitSha), changeSet.ProviderRef,
                GitHubLinks.PullRequest(pointer?.Provider, pointer?.RepositoryId, changeSet.ProviderRef), changeSet.ChangedPathMetadata, changeSet.RecordedAt,
                changeSet.Origin.ToString(), changeSet.Origin != ChangeSetOrigin.Agent ? null
                    : changeSet.SeenOnGitHubAt is not null ? "Confirmed"
                    : pointer is not null && telling.Contains(pointer.RepositoryId) && changeSet.RecordedAt >= since && changeSet.RecordedAt < DateTimeOffset.UtcNow - GitHubTakes
                        ? "NotSeen" : null);
        });
    }
}
