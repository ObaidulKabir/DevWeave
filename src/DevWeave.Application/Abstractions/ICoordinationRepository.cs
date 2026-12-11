using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Abstractions;

public interface IWorkPackageImpactSource
{
    Task<List<WorkPackage>> ListWorkPackagesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);
}

public interface ICoordinationRepository : IWorkPackageImpactSource
{
    // Channels
    Task AddChannelAsync(CoordinationChannel channel, CancellationToken ct = default);
    Task<CoordinationChannel?> GetChannelByIdAsync(TenantId tenantId, ChannelId id, CancellationToken ct = default);
    Task<List<CoordinationChannel>> ListChannelsByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);

    // Messages
    Task AddMessageAsync(CoordinationMessage message, CancellationToken ct = default);
    Task<List<CoordinationMessage>> ListMessagesAsync(TenantId tenantId, ChannelId channelId, long sinceSequence, int limit, CancellationToken ct = default);
    Task<CoordinationMessage?> GetMessageByIdAsync(TenantId tenantId, MessageId id, CancellationToken ct = default);
    Task<CoordinationMessage?> GetMessageByIdempotencyKeyAsync(TenantId tenantId, string idempotencyKey, CancellationToken ct = default);

    // Cursors
    Task UpsertCursorAsync(CoordinationCursor cursor, CancellationToken ct = default);
    Task<CoordinationCursor?> GetCursorAsync(TenantId tenantId, ChannelId channelId, PrincipalId principalId, CancellationToken ct = default);

    // Work Packages
    Task AddWorkPackageAsync(WorkPackage workPackage, CancellationToken ct = default);
    Task AddWorkPackageDependenciesAsync(IReadOnlyList<WorkPackageDependency> dependencies, CancellationToken ct = default);
    Task<List<WorkPackageDependency>> ListDependenciesByPackageAsync(TenantId tenantId, WorkPackageId packageId, CancellationToken ct = default);
    Task AddWorkPackageAssignmentAsync(WorkPackageAssignment assignment, CancellationToken ct = default);
    Task<WorkPackageAssignment?> GetAssignmentByPackageAsync(TenantId tenantId, WorkPackageId packageId, CancellationToken ct = default);
    Task<ParticipationOffer?> FindAcceptedOfferAsync(TenantId tenantId, CampaignId campaignId, RuntimeId runtimeId, CancellationToken ct = default);
    Task<WorkPackage?> GetWorkPackageByIdAsync(TenantId tenantId, WorkPackageId id, CancellationToken ct = default);
    Task<List<WorkPackage>> ListWorkPackagesByIdsAsync(
        TenantId tenantId, ProjectId projectId, IReadOnlyCollection<WorkPackageId> ids, CancellationToken ct = default);
    Task<WorkPackage?> GetWorkPackageByKeyAsync(TenantId tenantId, CampaignId campaignId, string key, CancellationToken ct = default);

    // Leases
    Task AddLeaseAsync(TaskLease lease, CancellationToken ct = default);
    Task<TaskLease?> GetLeaseByIdAsync(TenantId tenantId, LeaseId id, CancellationToken ct = default);
    Task<TaskLease?> GetActiveLeaseAsync(TenantId tenantId, WorkPackageId workPackageId, string resourceScope, CancellationToken ct = default);

    /// <summary>The active row for a scope, including one whose expiry has already passed.</summary>
    Task<TaskLease?> GetOccupyingLeaseAsync(TenantId tenantId, WorkPackageId workPackageId, string resourceScope, CancellationToken ct = default);
    Task<List<TaskLease>> ListLeasesByWorkPackageAsync(TenantId tenantId, WorkPackageId workPackageId, CancellationToken ct = default);
    Task<List<TaskLease>> ListActiveLeasesByRuntimeAsync(TenantId tenantId, RuntimeId runtimeId, CancellationToken ct = default);
    Task<List<TaskLease>> ListActiveLeasesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);

    // Runtimes
    Task AddRuntimeAsync(AgentRuntimeInstance runtime, CancellationToken ct = default);
    Task<AgentRuntimeInstance?> GetRuntimeByIdAsync(TenantId tenantId, RuntimeId id, CancellationToken ct = default);
    Task<AgentRuntimeInstance?> GetRuntimeBySessionKeyAsync(string sessionKey, CancellationToken ct = default);

    // Baselines
    Task AddBaselineAsync(PlanBaseline baseline, CancellationToken ct = default);
    Task<PlanBaseline?> GetBaselineByIdAsync(TenantId tenantId, BaselineId id, CancellationToken ct = default);
    Task<List<PlanBaseline>> ListBaselinesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);

    // Codebase Targets
    Task AddCodebaseTargetAsync(CodebaseTarget target, CancellationToken ct = default);
    Task<CodebaseTarget?> GetCodebaseTargetByIdAsync(TenantId tenantId, CodebaseTargetId id, CancellationToken ct = default);
    Task<List<CodebaseTarget>> ListCodebaseTargetsByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);
    Task<CodebaseTarget?> FindCodebaseTargetAsync(
        TenantId tenantId,
        ProjectId projectId,
        string provider,
        string repositoryId,
        string targetBranch,
        string baseCommitSha,
        CancellationToken ct = default);

    // Change Sets
    Task AddChangeSetAsync(ChangeSet changeSet, CancellationToken ct = default);
    Task<ChangeSet?> GetChangeSetByIdAsync(TenantId tenantId, ChangeSetId id, CancellationToken ct = default);
    /// <summary>The newest change sets of the project, or of one work package in it.</summary>
    Task<List<ChangeSet>> ListChangeSetsByProjectAsync(
        TenantId tenantId, ProjectId projectId, WorkPackageId? workPackageId, int limit, CancellationToken ct = default);
    Task<List<ChangeSet>> ListChangeSetsByIdsAsync(
        TenantId tenantId, ProjectId projectId, IReadOnlyCollection<ChangeSetId> ids, CancellationToken ct = default);
    /// <summary>Every change set of the package, to be changed.</summary>
    Task<List<ChangeSet>> ListChangeSetsOfPackageAsync(TenantId tenantId, ProjectId projectId, WorkPackageId workPackageId, CancellationToken ct = default);
    /// <summary>The lease a branch belongs to, also when it has ended.</summary>
    Task<TaskLease?> GetLeaseByBranchAsync(TenantId tenantId, ProjectId projectId, string branch, CancellationToken ct = default);
    /// <summary>The leases that are active and have not run out at this time.</summary>
    Task<List<TaskLease>> ListLiveLeasesAsync(TenantId tenantId, ProjectId projectId, DateTimeOffset at, CancellationToken ct = default);
    Task<ChangeSet?> GetChangeSetByIdempotencyKeyAsync(TenantId tenantId, string idempotencyKey, CancellationToken ct = default);

    // Offers
    Task AddOfferAsync(ParticipationOffer offer, CancellationToken ct = default);
    Task<ParticipationOffer?> GetOfferByIdAsync(TenantId tenantId, ParticipationOfferId id, CancellationToken ct = default);

    // Integration Queue
    Task AddQueueItemAsync(IntegrationQueueItem item, CancellationToken ct = default);
    Task<IntegrationQueueItem?> GetQueueItemByIdAsync(TenantId tenantId, IntegrationQueueItemId id, CancellationToken ct = default);
    Task<List<IntegrationQueueItem>> ListQueueItemsByProjectAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default);
    /// <summary>The newest integrations asked for with a change set of this work package.</summary>
    Task<List<IntegrationQueueItem>> ListQueueItemsByPackageAsync(
        TenantId tenantId, ProjectId projectId, WorkPackageId workPackageId, int limit, CancellationToken ct = default);
    Task<IntegrationQueueItem?> GetQueueItemByIdempotencyKeyAsync(TenantId tenantId, string idempotencyKey, CancellationToken ct = default);

    // Kill Switches
    Task AddKillSwitchAsync(CoordinationKillSwitch killSwitch, CancellationToken ct = default);
    /// <summary>A stop holds in the project it was made in. One without a project holds in all of them.</summary>
    Task<bool> IsTargetKilledAsync(TenantId tenantId, ProjectId? projectId, KillSwitchTargetType type, Guid targetId, CancellationToken ct = default);
    Task<CoordinationKillSwitch?> GetKillSwitchAsync(TenantId tenantId, Guid id, CancellationToken ct = default);
    /// <summary>The stops that hold in a project now, newest first.</summary>
    Task<List<CoordinationKillSwitch>> ListActiveKillSwitchesAsync(TenantId tenantId, ProjectId projectId, KillSwitchTargetType type, CancellationToken ct = default);

    // Campaigns
    Task<ExecutionCampaign?> GetCampaignByIdAsync(TenantId tenantId, CampaignId id, CancellationToken ct = default);
    Task<List<ExecutionCampaign>> ListCampaignsByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);
    Task AddCampaignAsync(ExecutionCampaign campaign, CancellationToken ct = default);
    Task AddCampaignPinsAsync(IReadOnlyList<CampaignCodebasePin> pins, CancellationToken ct = default);
    Task<List<CampaignCodebasePin>> ListPinsByCampaignsAsync(
        TenantId tenantId, IReadOnlyCollection<CampaignId> campaignIds, CancellationToken ct = default);

    // Work packages by campaign
    Task<List<WorkPackage>> ListWorkPackagesByCampaignAsync(TenantId tenantId, CampaignId campaignId, CancellationToken ct = default);

    // Agent workthroughs (outcome narratives; not acceptance)
    Task AddWorkthroughAsync(WorkPackageWorkthrough workthrough, CancellationToken ct = default);
    Task<WorkPackageWorkthrough?> GetLatestWorkthroughAsync(TenantId tenantId, WorkPackageId workPackageId, CancellationToken ct = default);
    Task<List<WorkPackageWorkthrough>> ListWorkthroughsAsync(TenantId tenantId, WorkPackageId workPackageId, CancellationToken ct = default);

    // Runtimes by project
    Task<List<AgentRuntimeInstance>> ListRuntimesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);

    /// <summary>Open campaigns are Proposed, Active, or Suspended. A null project counts the whole tenant.</summary>
    Task<int> CountOpenCampaignsAsync(TenantId tenantId, ProjectId? projectId, CancellationToken ct = default);
}
