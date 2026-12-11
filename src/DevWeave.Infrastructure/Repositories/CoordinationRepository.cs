using DevWeave.Application.Abstractions;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

public sealed class CoordinationRepository : ICoordinationRepository
{
    private readonly DevWeaveDbContext _context;

    public CoordinationRepository(DevWeaveDbContext context)
    {
        _context = context;
    }

    public async Task AddChannelAsync(CoordinationChannel channel, CancellationToken ct = default)
    {
        await _context.CoordinationChannels.AddAsync(channel, ct);
    }

    public async Task<CoordinationChannel?> GetChannelByIdAsync(TenantId tenantId, ChannelId id, CancellationToken ct = default)
    {
        return await _context.CoordinationChannels
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, ct);
    }

    public async Task<List<CoordinationChannel>> ListChannelsByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        return await _context.CoordinationChannels
            .Where(c => c.TenantId == tenantId && c.ProjectId == projectId)
            .ToListAsync(ct);
    }

    public async Task AddMessageAsync(CoordinationMessage message, CancellationToken ct = default)
    {
        await _context.CoordinationMessages.AddAsync(message, ct);
    }

    public async Task<List<CoordinationMessage>> ListMessagesAsync(TenantId tenantId, ChannelId channelId, long sinceSequence, int limit, CancellationToken ct = default)
    {
        return await _context.CoordinationMessages
            .Where(m => m.TenantId == tenantId && m.ChannelId == channelId && m.Sequence > sinceSequence)
            .OrderBy(m => m.Sequence)
            .Take(limit)
            .ToListAsync(ct);
    }

    public async Task<CoordinationMessage?> GetMessageByIdAsync(TenantId tenantId, MessageId id, CancellationToken ct = default)
    {
        return await _context.CoordinationMessages
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.Id == id, ct);
    }

    public async Task<CoordinationMessage?> GetMessageByIdempotencyKeyAsync(TenantId tenantId, string idempotencyKey, CancellationToken ct = default)
    {
        return await _context.CoordinationMessages
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.IdempotencyKey == idempotencyKey, ct);
    }

    public async Task UpsertCursorAsync(CoordinationCursor cursor, CancellationToken ct = default)
    {
        var existing = await _context.CoordinationCursors
            .FirstOrDefaultAsync(c => c.ChannelId == cursor.ChannelId && c.PrincipalId == cursor.PrincipalId, ct);

        if (existing == null)
        {
            await _context.CoordinationCursors.AddAsync(cursor, ct);
        }
        else
        {
            existing.UpdateNotified(cursor.LastNotifiedSequence);
            existing.UpdateRead(cursor.LastReadSequence);
            existing.UpdateAcknowledged(cursor.LastAcknowledgedSequence);
            existing.UpdateAccepted(cursor.LastAcceptedSequence);
        }
    }

    public async Task<CoordinationCursor?> GetCursorAsync(TenantId tenantId, ChannelId channelId, PrincipalId principalId, CancellationToken ct = default)
    {
        return await _context.CoordinationCursors
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.ChannelId == channelId && c.PrincipalId == principalId, ct);
    }

    public async Task AddCampaignAsync(ExecutionCampaign campaign, CancellationToken ct = default)
    {
        await _context.ExecutionCampaigns.AddAsync(campaign, ct);
    }

    public async Task AddCampaignPinsAsync(IReadOnlyList<CampaignCodebasePin> pins, CancellationToken ct = default)
    {
        if (pins.Count == 0)
            return;

        await _context.CampaignCodebasePins.AddRangeAsync(pins, ct);
    }

    public async Task<List<CampaignCodebasePin>> ListPinsByCampaignsAsync(
        TenantId tenantId, IReadOnlyCollection<CampaignId> campaignIds, CancellationToken ct = default)
    {
        if (campaignIds.Count == 0)
            return [];

        var ids = campaignIds.ToArray();
        return await _context.CampaignCodebasePins
            .Where(pin => pin.TenantId == tenantId && ids.Contains(pin.CampaignId))
            .OrderBy(pin => pin.RepositoryId)
            .ThenBy(pin => pin.BaseCommitSha)
            .ToListAsync(ct);
    }

    public async Task<ExecutionCampaign?> GetCampaignByIdAsync(TenantId tenantId, CampaignId id, CancellationToken ct = default)
    {
        return await _context.ExecutionCampaigns
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, ct);
    }

    public async Task<int> CountOpenCampaignsAsync(TenantId tenantId, ProjectId? projectId, CancellationToken ct = default)
    {
        var query = _context.ExecutionCampaigns.Where(c =>
            c.TenantId == tenantId &&
            (c.Status == CampaignStatus.Proposed || c.Status == CampaignStatus.Active || c.Status == CampaignStatus.Suspended));
        if (projectId is not null)
            query = query.Where(c => c.ProjectId == projectId);
        return await query.CountAsync(ct);
    }

    public async Task<List<ExecutionCampaign>> ListCampaignsByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        return await _context.ExecutionCampaigns
            .Where(c => c.TenantId == tenantId && c.ProjectId == projectId)
            .ToListAsync(ct);
    }

    public async Task AddWorkPackageAsync(WorkPackage workPackage, CancellationToken ct = default)
    {
        await _context.WorkPackages.AddAsync(workPackage, ct);
    }

    public async Task AddWorkPackageDependenciesAsync(IReadOnlyList<WorkPackageDependency> dependencies, CancellationToken ct = default)
    {
        if (dependencies.Count == 0)
            return;
        await _context.WorkPackageDependencies.AddRangeAsync(dependencies, ct);
    }

    public async Task<List<WorkPackageDependency>> ListDependenciesByPackageAsync(
        TenantId tenantId, WorkPackageId packageId, CancellationToken ct = default)
    {
        return await _context.WorkPackageDependencies
            .Where(dependency => dependency.TenantId == tenantId && dependency.PackageId == packageId)
            .OrderBy(dependency => dependency.DependsOnPackageId)
            .ToListAsync(ct);
    }

    public async Task AddWorkPackageAssignmentAsync(WorkPackageAssignment assignment, CancellationToken ct = default)
    {
        await _context.WorkPackageAssignments.AddAsync(assignment, ct);
    }

    public async Task<WorkPackageAssignment?> GetAssignmentByPackageAsync(
        TenantId tenantId, WorkPackageId packageId, CancellationToken ct = default)
    {
        return await _context.WorkPackageAssignments
            .FirstOrDefaultAsync(assignment => assignment.TenantId == tenantId && assignment.PackageId == packageId, ct);
    }

    public async Task<ParticipationOffer?> FindAcceptedOfferAsync(
        TenantId tenantId, CampaignId campaignId, RuntimeId runtimeId, CancellationToken ct = default)
    {
        return await _context.ParticipationOffers
            .Where(offer => offer.TenantId == tenantId
                && offer.CampaignId == campaignId
                && offer.RuntimeId == runtimeId
                && offer.Status == ParticipationOfferStatus.Accepted)
            .OrderByDescending(offer => offer.DecidedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<WorkPackage?> GetWorkPackageByIdAsync(TenantId tenantId, WorkPackageId id, CancellationToken ct = default)
    {
        return await _context.WorkPackages
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == id, ct);
    }

    public async Task<WorkPackage?> GetWorkPackageByKeyAsync(TenantId tenantId, CampaignId campaignId, string key, CancellationToken ct = default)
    {
        return await _context.WorkPackages
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.CampaignId == campaignId && w.Key == key, ct);
    }

    public async Task<List<WorkPackage>> ListWorkPackagesByCampaignAsync(TenantId tenantId, CampaignId campaignId, CancellationToken ct = default)
    {
        return await _context.WorkPackages
            .Where(w => w.TenantId == tenantId && w.CampaignId == campaignId)
            .OrderByDescending(w => w.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<List<WorkPackage>> ListWorkPackagesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        return await _context.WorkPackages
            .Where(w => w.TenantId == tenantId && w.ProjectId == projectId)
            .OrderByDescending(w => w.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task AddWorkthroughAsync(WorkPackageWorkthrough workthrough, CancellationToken ct = default)
    {
        await _context.WorkPackageWorkthroughs.AddAsync(workthrough, ct);
    }

    public async Task<WorkPackageWorkthrough?> GetLatestWorkthroughAsync(TenantId tenantId, WorkPackageId workPackageId, CancellationToken ct = default)
    {
        return await _context.WorkPackageWorkthroughs
            .Where(w => w.TenantId == tenantId && w.WorkPackageId == workPackageId)
            .OrderByDescending(w => w.RecordedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<WorkPackageWorkthrough>> ListWorkthroughsAsync(TenantId tenantId, WorkPackageId workPackageId, CancellationToken ct = default)
    {
        return await _context.WorkPackageWorkthroughs
            .Where(w => w.TenantId == tenantId && w.WorkPackageId == workPackageId)
            .OrderByDescending(w => w.RecordedAt)
            .ToListAsync(ct);
    }

    public async Task AddLeaseAsync(TaskLease lease, CancellationToken ct = default)
    {
        await _context.TaskLeases.AddAsync(lease, ct);
    }

    public async Task<TaskLease?> GetLeaseByIdAsync(TenantId tenantId, LeaseId id, CancellationToken ct = default)
    {
        return await _context.TaskLeases
            .FirstOrDefaultAsync(l => l.TenantId == tenantId && l.Id == id, ct);
    }

    public async Task<TaskLease?> GetActiveLeaseAsync(TenantId tenantId, WorkPackageId workPackageId, string resourceScope, CancellationToken ct = default)
    {
        return await _context.TaskLeases
            .FirstOrDefaultAsync(l => l.TenantId == tenantId && 
                                     l.WorkPackageId == workPackageId && 
                                     l.ResourceScope == resourceScope && 
                                     l.Status == LeaseStatus.Active && 
                                     l.ExpiresAt > DateTimeOffset.UtcNow, ct);
    }

    public async Task<TaskLease?> GetOccupyingLeaseAsync(TenantId tenantId, WorkPackageId workPackageId, string resourceScope, CancellationToken ct = default)
    {
        return await _context.TaskLeases
            .FirstOrDefaultAsync(l => l.TenantId == tenantId &&
                                     l.WorkPackageId == workPackageId &&
                                     l.ResourceScope == resourceScope &&
                                     l.Status == LeaseStatus.Active, ct);
    }

    public async Task<List<TaskLease>> ListLeasesByWorkPackageAsync(TenantId tenantId, WorkPackageId workPackageId, CancellationToken ct = default)
    {
        // Tracked: a continuation revokes these leases in the same unit of work.
        return await _context.TaskLeases
            .Where(l => l.TenantId == tenantId && l.WorkPackageId == workPackageId)
            .ToListAsync(ct);
    }

    public async Task<List<TaskLease>> ListActiveLeasesByRuntimeAsync(TenantId tenantId, RuntimeId runtimeId, CancellationToken ct = default)
    {
        return await _context.TaskLeases
            .Where(l => l.TenantId == tenantId && l.RuntimeId == runtimeId && l.Status == LeaseStatus.Active)
            .ToListAsync(ct);
    }

    public async Task<List<TaskLease>> ListActiveLeasesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await _context.TaskLeases
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId
                        && l.ProjectId == projectId
                        && l.Status == LeaseStatus.Active
                        && l.ExpiresAt > now)
            .OrderBy(l => l.ExpiresAt)
            .ToListAsync(ct);
    }

    public async Task AddRuntimeAsync(AgentRuntimeInstance runtime, CancellationToken ct = default)
    {
        await _context.AgentRuntimeInstances.AddAsync(runtime, ct);
    }

    public async Task<AgentRuntimeInstance?> GetRuntimeByIdAsync(TenantId tenantId, RuntimeId id, CancellationToken ct = default)
    {
        return await _context.AgentRuntimeInstances
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);
    }

    public async Task<AgentRuntimeInstance?> GetRuntimeBySessionKeyAsync(string sessionKey, CancellationToken ct = default)
    {
        return await _context.AgentRuntimeInstances
            .FirstOrDefaultAsync(r => r.SessionKey == sessionKey, ct);
    }

    public async Task<List<AgentRuntimeInstance>> ListRuntimesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        return await _context.AgentRuntimeInstances
            .Where(r => r.TenantId == tenantId && r.ProjectId == projectId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);
    }

    // Baselines
    public async Task AddBaselineAsync(PlanBaseline baseline, CancellationToken ct = default)
    {
        await _context.PlanBaselines.AddAsync(baseline, ct);
    }

    public async Task<PlanBaseline?> GetBaselineByIdAsync(TenantId tenantId, BaselineId id, CancellationToken ct = default)
    {
        return await _context.PlanBaselines
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == id, ct);
    }

    public async Task<List<PlanBaseline>> ListBaselinesByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        return await _context.PlanBaselines
            .Where(b => b.TenantId == tenantId && b.ProjectId == projectId)
            .OrderByDescending(b => b.ExpectedPlanVersion)
            .ThenByDescending(b => b.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<List<WorkPackage>> ListWorkPackagesByIdsAsync(
        TenantId tenantId, ProjectId projectId, IReadOnlyCollection<WorkPackageId> ids, CancellationToken ct = default) =>
        ids.Count == 0 ? [] : await _context.WorkPackages.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.ProjectId == projectId && ids.Contains(p.Id))
            .ToListAsync(ct);

    // Codebase Targets
    public async Task AddCodebaseTargetAsync(CodebaseTarget target, CancellationToken ct = default)
    {
        await _context.CodebaseTargets.AddAsync(target, ct);
    }

    public async Task<CodebaseTarget?> GetCodebaseTargetByIdAsync(TenantId tenantId, CodebaseTargetId id, CancellationToken ct = default)
    {
        return await _context.CodebaseTargets
            .FirstOrDefaultAsync(t => t.TenantId == tenantId && t.Id == id, ct);
    }

    public async Task<List<CodebaseTarget>> ListCodebaseTargetsByProjectAsync(
        TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        return await _context.CodebaseTargets
            .Where(t => t.TenantId == tenantId && t.ProjectId == projectId)
            .OrderBy(t => t.Provider)
            .ThenBy(t => t.RepositoryId)
            .ThenBy(t => t.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<CodebaseTarget?> FindCodebaseTargetAsync(
        TenantId tenantId,
        ProjectId projectId,
        string provider,
        string repositoryId,
        string targetBranch,
        string baseCommitSha,
        CancellationToken ct = default)
    {
        return await _context.CodebaseTargets.FirstOrDefaultAsync(
            t => t.TenantId == tenantId &&
                 t.ProjectId == projectId &&
                 t.Provider == provider &&
                 t.RepositoryId == repositoryId &&
                 t.TargetBranch == targetBranch &&
                 t.BaseCommitSha == baseCommitSha,
            ct);
    }

    // Change Sets
    public async Task AddChangeSetAsync(ChangeSet changeSet, CancellationToken ct = default)
    {
        await _context.ChangeSets.AddAsync(changeSet, ct);
    }

    public async Task<ChangeSet?> GetChangeSetByIdAsync(TenantId tenantId, ChangeSetId id, CancellationToken ct = default)
    {
        return await _context.ChangeSets
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == id, ct);
    }

    public Task<List<ChangeSet>> ListChangeSetsByProjectAsync(
        TenantId tenantId, ProjectId projectId, WorkPackageId? workPackageId, int limit, CancellationToken ct = default)
    {
        var changeSets = _context.ChangeSets.AsNoTracking().Where(c => c.TenantId == tenantId && c.ProjectId == projectId);
        if (workPackageId is not null)
            changeSets = changeSets.Where(c => c.WorkPackageId == workPackageId);
        return changeSets.OrderByDescending(c => c.RecordedAt).Take(limit).ToListAsync(ct);
    }

    public async Task<List<ChangeSet>> ListChangeSetsByIdsAsync(
        TenantId tenantId, ProjectId projectId, IReadOnlyCollection<ChangeSetId> ids, CancellationToken ct = default) =>
        ids.Count == 0 ? [] : await _context.ChangeSets.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ProjectId == projectId && ids.Contains(c.Id))
            .ToListAsync(ct);

    public Task<List<ChangeSet>> ListChangeSetsOfPackageAsync(TenantId tenantId, ProjectId projectId, WorkPackageId workPackageId, CancellationToken ct = default) =>
        _context.ChangeSets.Where(c => c.TenantId == tenantId && c.ProjectId == projectId && c.WorkPackageId == workPackageId).ToListAsync(ct);

    public Task<TaskLease?> GetLeaseByBranchAsync(TenantId tenantId, ProjectId projectId, string branch, CancellationToken ct = default) =>
        // Work that goes on under a newer plan keeps its branch, so two leases can have it. The newest one counts.
        _context.TaskLeases.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.ProjectId == projectId && l.Branch == branch)
            .OrderByDescending(l => l.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<List<TaskLease>> ListLiveLeasesAsync(TenantId tenantId, ProjectId projectId, DateTimeOffset at, CancellationToken ct = default) =>
        _context.TaskLeases.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.ProjectId == projectId && l.Status == LeaseStatus.Active && l.ExpiresAt > at)
            .OrderBy(l => l.CreatedAt)
            .ToListAsync(ct);

    public async Task<ChangeSet?> GetChangeSetByIdempotencyKeyAsync(TenantId tenantId, string idempotencyKey, CancellationToken ct = default)
    {
        return await _context.ChangeSets
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && 
                                     c.ProviderRef == idempotencyKey, ct); // Using ProviderRef as idempotency key for now
    }

    // Offers
    public async Task AddOfferAsync(ParticipationOffer offer, CancellationToken ct = default)
    {
        await _context.ParticipationOffers.AddAsync(offer, ct);
    }

    public async Task<ParticipationOffer?> GetOfferByIdAsync(TenantId tenantId, ParticipationOfferId id, CancellationToken ct = default)
    {
        return await _context.ParticipationOffers
            .FirstOrDefaultAsync(o => o.TenantId == tenantId && o.Id == id, ct);
    }

    // Integration Queue
    public async Task AddQueueItemAsync(IntegrationQueueItem item, CancellationToken ct = default)
    {
        await _context.IntegrationQueueItems.AddAsync(item, ct);
    }

    public async Task<IntegrationQueueItem?> GetQueueItemByIdAsync(TenantId tenantId, IntegrationQueueItemId id, CancellationToken ct = default)
    {
        return await _context.IntegrationQueueItems
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.Id == id, ct);
    }

    public Task<List<IntegrationQueueItem>> ListQueueItemsByProjectAsync(
        TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default) =>
        _context.IntegrationQueueItems.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.ProjectId == projectId)
            .OrderByDescending(i => i.CreatedAt)
            .Take(limit)
            .ToListAsync(ct);

    public Task<List<IntegrationQueueItem>> ListQueueItemsByPackageAsync(
        TenantId tenantId, ProjectId projectId, WorkPackageId workPackageId, int limit, CancellationToken ct = default) =>
        _context.IntegrationQueueItems.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.ProjectId == projectId && _context.ChangeSets.Any(c =>
                c.TenantId == tenantId && c.ProjectId == projectId && c.WorkPackageId == workPackageId && c.Id == i.ChangeSetId))
            .OrderByDescending(i => i.CreatedAt)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IntegrationQueueItem?> GetQueueItemByIdempotencyKeyAsync(TenantId tenantId, string idempotencyKey, CancellationToken ct = default)
    {
        return await _context.IntegrationQueueItems
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.IdempotencyKey == idempotencyKey, ct);
    }

    // Kill Switches
    public async Task AddKillSwitchAsync(CoordinationKillSwitch killSwitch, CancellationToken ct = default)
    {
        await _context.CoordinationKillSwitches.AddAsync(killSwitch, ct);
    }

    public async Task<CoordinationKillSwitch?> GetKillSwitchAsync(TenantId tenantId, Guid id, CancellationToken ct = default) =>
        await _context.CoordinationKillSwitches.FirstOrDefaultAsync(k => k.TenantId == tenantId && k.Id == id, ct);

    public async Task<List<CoordinationKillSwitch>> ListActiveKillSwitchesAsync(
        TenantId tenantId, ProjectId projectId, KillSwitchTargetType type, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await _context.CoordinationKillSwitches
            .Where(k => k.TenantId == tenantId && (k.ProjectId == null || k.ProjectId == projectId) && k.TargetType == type &&
                        k.IsActive && (k.ExpiresAt == null || k.ExpiresAt > now))
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<bool> IsTargetKilledAsync(TenantId tenantId, ProjectId? projectId, KillSwitchTargetType type, Guid targetId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await _context.CoordinationKillSwitches
            .AnyAsync(k => k.TenantId == tenantId && 
                          (k.ProjectId == null || k.ProjectId == projectId) &&
                          k.TargetType == type && 
                          k.TargetId == targetId && 
                          k.IsActive &&
                          (k.ExpiresAt == null || k.ExpiresAt > now), ct);
    }
}
