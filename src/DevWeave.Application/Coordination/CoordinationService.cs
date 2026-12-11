using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Security;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Application.Planning;
using DevWeave.Application.SourceControl;
using DevWeave.Application.Specifications;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.SourceControl;
using DevWeave.Domain.Specifications;

namespace DevWeave.Application.Coordination;

public sealed class CoordinationService : 
    ICoordinationChannels, 
    IRuntimeRegistry, 
    ICampaignCoordinator, 
    ILeaseAuthority,
    IPlanBaselines,
    ICodebaseRegistry,
    IProjectMcpDirectory,
    IParticipationScheduler,
    IIntegrationQueue,
    IKillSwitchAuthority,
    IWorkStatusReader
{
    private readonly ICoordinationRepository _repository;
    private readonly IUnitOfWork _uow;
    private readonly IRepositoryReferenceAdapter _git;
    private readonly PlanLockReview _planLock;
    private readonly IAuditRepository _audit;
    private readonly IPlanDesignRepository _plans;
    private readonly IKnowledgeItemRepository _knowledge;
    private readonly IProjectMembershipRepository _memberships;
    private readonly IKnowledgeRevisionRepository _revisions;
    private readonly IWorkPlanningRepository _work;
    private readonly SpecCatalogService _specCatalog;
    private readonly IContentInspector _inspector;
    private readonly IPlanBaselineManifestRepository _baselineManifests;
    private readonly IProjectEventRepository _projectEvents;
    private readonly IRelationshipRepository _relationships;
    private readonly IProjectRepository _projects;
    private readonly ILifecycleProfileRepository _lifecycleProfiles;
    private readonly IPlanRebaseDecisionRepository _rebaseDecisions;
    private readonly IContextPackageRepository _contexts;
    private readonly ISemanticConflictRepository _semanticConflicts;
    private readonly IEntitlementEvaluator? _entitlements;
    private readonly IMembershipRepository? _tenantMemberships;
    private readonly PlanVersionChange _versionChange;
    private readonly SourceControlRules _rules;
    private readonly ISourceControlRepository _sourceControl;
    private readonly IPrincipalRepository _principals;
    private readonly IWorkClaimGate _gate;

    public CoordinationService(
        ICoordinationRepository repository,
        IUnitOfWork uow,
        IRepositoryReferenceAdapter git,
        PlanLockReview planLock,
        IAuditRepository audit,
        IPlanDesignRepository plans,
        IKnowledgeItemRepository knowledge,
        IProjectMembershipRepository memberships,
        IKnowledgeRevisionRepository revisions,
        IWorkPlanningRepository work,
        SpecCatalogService specCatalog,
        IContentInspector inspector,
        IPlanBaselineManifestRepository baselineManifests,
        IProjectEventRepository projectEvents,
        IRelationshipRepository relationships,
        IProjectRepository projects,
        ILifecycleProfileRepository lifecycleProfiles,
        IPlanRebaseDecisionRepository rebaseDecisions,
        IContextPackageRepository contexts,
        ISemanticConflictRepository semanticConflicts,
        PlanVersionChange versionChange,
        SourceControlRules rules,
        ISourceControlRepository sourceControl,
        IPrincipalRepository principals,
        IWorkClaimGate gate,
        IEntitlementEvaluator? entitlements = null,
        IMembershipRepository? tenantMemberships = null)
    {
        _repository = repository;
        _uow = uow;
        _git = git;
        _planLock = planLock;
        _audit = audit;
        _plans = plans;
        _knowledge = knowledge;
        _memberships = memberships;
        _revisions = revisions;
        _work = work;
        _specCatalog = specCatalog;
        _inspector = inspector;
        _baselineManifests = baselineManifests;
        _projectEvents = projectEvents;
        _relationships = relationships;
        _projects = projects;
        _lifecycleProfiles = lifecycleProfiles;
        _rebaseDecisions = rebaseDecisions;
        _contexts = contexts;
        _semanticConflicts = semanticConflicts;
        _versionChange = versionChange;
        _rules = rules;
        _sourceControl = sourceControl;
        _principals = principals;
        _gate = gate;
        _entitlements = entitlements;
        _tenantMemberships = tenantMemberships;
    }

    // --- IRuntimeRegistry ---

    public async Task<Guid> RegisterAsync(AuthorizedScope scope, RuntimeRegistration registration, CancellationToken ct = default)
    {
        var runtime = AgentRuntimeInstance.Register(
            scope.TenantId,
            scope.ProjectId!,
            new PrincipalId(registration.AgentPrincipalId),
            registration.AttestationRef, // Using AttestationRef as session key for now
            registration.RuntimeClass,
            registration.ProtocolVersion,
            registration.ExecutionLocation,
            registration.Provider,
            registration.WorkspaceProvider,
            registration.BillingMeter,
            registration.Capabilities);

        await _repository.AddRuntimeAsync(runtime, ct);
        await RecordStepAsync(scope, "agent.connected", "AgentRuntime", runtime.Id.Value, runtime.RuntimeClass, null, ct);
        await _uow.SaveChangesAsync(ct);
        return runtime.Id.Value;
    }

    public async Task HeartbeatAsync(AuthorizedScope scope, Guid runtimeId, DateTimeOffset observedAt, CancellationToken ct = default)
    {
        var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, new RuntimeId(runtimeId), ct)
            ?? throw new NotFoundException("Runtime instance not found.");
        if (runtime.ProjectId != scope.ProjectId)
            throw new NotFoundException("Runtime instance not found.");
        if (runtime.Status != RuntimeStatus.Connected)
            throw new ConflictException("The runtime is disconnected and cannot record a heartbeat.");

        runtime.Heartbeat(observedAt);
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Every call an agent makes over MCP says that it is there. One write a minute is enough to tell whether it is online.
    /// </summary>
    public async Task SeenAsync(AuthorizedScope scope, Guid runtimeId, CancellationToken ct = default)
    {
        if (runtimeId == Guid.Empty)
            return;
        var now = DateTimeOffset.UtcNow;
        var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, new RuntimeId(runtimeId), ct);
        if (runtime is null || runtime.ProjectId != scope.ProjectId || runtime.PrincipalId != scope.ActorId ||
            runtime.Status != RuntimeStatus.Connected || now - runtime.LastHeartbeatAt < SeenInterval)
            return;
        runtime.Heartbeat(now);
        await _uow.SaveChangesAsync(ct);
    }

    private static readonly TimeSpan SeenInterval = TimeSpan.FromMinutes(1);

    public async Task RevokeAsync(AuthorizedScope scope, Guid runtimeId, CancellationToken ct = default)
    {
        var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, new RuntimeId(runtimeId), ct)
            ?? throw new NotFoundException("Runtime instance not found.");
        if (runtime.ProjectId != scope.ProjectId)
            throw new NotFoundException("Runtime instance not found.");

        runtime.Disconnect();
        foreach (var lease in await _repository.ListActiveLeasesByRuntimeAsync(scope.TenantId, runtime.Id, ct))
            lease.Expire();
        await RecordStepAsync(scope, "agent.disconnected", "AgentRuntime", runtime.Id.Value, runtime.RuntimeClass, null, ct);
        await _uow.SaveChangesAsync(ct);
    }

    // --- ICoordinationChannels ---

    public async Task<Guid> OpenAsync(AuthorizedScope scope, string channelType, Guid? campaignId, Guid? workPackageId, CancellationToken ct = default)
    {
        await RequireProjectParticipantAsync(scope, scope.ProjectId!, ct);
        var channel = CoordinationChannel.Open(
            scope.TenantId,
            scope.ProjectId!,
            channelType,
            "Internal", // Default for MVP
            campaignId.HasValue ? new CampaignId(campaignId.Value) : null,
            workPackageId.HasValue ? new WorkPackageId(workPackageId.Value) : null);

        await _repository.AddChannelAsync(channel, ct);
        await _uow.SaveChangesAsync(ct);
        return channel.Id.Value;
    }

    public async Task<MessageView> SendAsync(AuthorizedScope scope, Guid runtimeId, MessageDraft draft, CancellationToken ct = default)
    {
        var channel = await RequireParticipantChannelAsync(scope, draft.ChannelId, ct);

        // Idempotency check
        var existing = await _repository.GetMessageByIdempotencyKeyAsync(scope.TenantId, draft.IdempotencyKey, ct);
        if (existing != null) return Map(existing);

        var message = CoordinationMessage.Create(
            scope.TenantId,
            scope.ProjectId!,
            channel.Id,
            scope.ActorId,
            new RuntimeId(runtimeId),
            channel.NextSequence(),
            draft.MessageType,
            draft.SchemaVersion,
            draft.AllowedMetadataJson,
            draft.IdempotencyKey,
            draft.ParentMessageId.HasValue ? new MessageId(draft.ParentMessageId.Value) : null);

        await _repository.AddMessageAsync(message, ct);
        await _uow.SaveChangesAsync(ct);
        return Map(message);
    }

    public async Task<Page<MessageView>> ReplayAsync(AuthorizedScope scope, Guid channelId, long afterSequence, int limit, CancellationToken ct = default)
    {
        await RequireParticipantChannelAsync(scope, channelId, ct);
        var messages = await _repository.ListMessagesAsync(scope.TenantId, new ChannelId(channelId), afterSequence, limit, ct);
        if (messages.Count > 0)
            await AdvanceCursorAsync(scope, channelId, messages[^1].Sequence, cursor => cursor.UpdateRead(messages[^1].Sequence), ct);
        var items = messages.Select(Map).ToList();
        return new Page<MessageView>(items, null);
    }

    public async Task AcknowledgeAsync(AuthorizedScope scope, Guid channelId, long processedThroughSequence, CancellationToken ct = default)
    {
        await RequireParticipantChannelAsync(scope, channelId, ct);
        await RequireMessageSequenceAsync(scope, channelId, processedThroughSequence, ct);
        await AdvanceCursorAsync(scope, channelId, processedThroughSequence, cursor => cursor.UpdateAcknowledged(processedThroughSequence), ct);
    }

    public async Task NotifyAsync(AuthorizedScope scope, Guid channelId, long throughSequence, CancellationToken ct = default)
    {
        await RequireParticipantChannelAsync(scope, channelId, ct);
        await RequireMessageSequenceAsync(scope, channelId, throughSequence, ct);
        await AdvanceCursorAsync(scope, channelId, throughSequence, cursor => cursor.UpdateNotified(throughSequence), ct);
    }

    public async Task AcceptAsync(AuthorizedScope scope, Guid channelId, long throughSequence, CancellationToken ct = default)
    {
        await RequireParticipantChannelAsync(scope, channelId, ct);
        await RequireMessageSequenceAsync(scope, channelId, throughSequence, ct);
        await AdvanceCursorAsync(scope, channelId, throughSequence, cursor => cursor.UpdateAccepted(throughSequence), ct);
    }

    public async Task<MessageDeliveryView> DeliveryAsync(AuthorizedScope scope, Guid channelId, long throughSequence, CancellationToken ct = default)
    {
        await RequireParticipantChannelAsync(scope, channelId, ct);
        await RequireMessageSequenceAsync(scope, channelId, throughSequence, ct);
        var cursor = await _repository.GetCursorAsync(scope.TenantId, new ChannelId(channelId), scope.ActorId, ct);
        var delivery = MessageDelivery.ForSequence(throughSequence, cursor);
        return new MessageDeliveryView(delivery.Persisted, delivery.Notified, delivery.Read, delivery.Acknowledged, delivery.Accepted);
    }

    private async Task<CoordinationChannel> RequireParticipantChannelAsync(AuthorizedScope scope, Guid channelId, CancellationToken ct)
    {
        var channel = await _repository.GetChannelByIdAsync(scope.TenantId, new ChannelId(channelId), ct)
            ?? throw new NotFoundException("Channel not found.");
        if (scope.ProjectId is not null && scope.ProjectId != channel.ProjectId)
            throw new NotFoundException("Channel not found.");
        await RequireProjectParticipantAsync(scope, channel.ProjectId, ct);
        return channel;
    }

    private async Task RequireProjectParticipantAsync(AuthorizedScope scope, ProjectId projectId, CancellationToken ct)
    {
        var role = await TenantProjectAccess.ResolveProjectRoleAsync(
            _memberships, scope.TenantId, projectId, scope.ActorId, ct, _tenantMemberships);
        if (role is null || role == ProjectRole.Viewer)
            throw new NotFoundException("Channel not found.");
    }

    private async Task AdvanceCursorAsync(
        AuthorizedScope scope, Guid channelId, long sequence, Action<CoordinationCursor> advance, CancellationToken ct)
    {
        if (sequence < 1)
            return;

        var cursor = await _repository.GetCursorAsync(scope.TenantId, new ChannelId(channelId), scope.ActorId, ct);
        if (cursor == null)
        {
            cursor = CoordinationCursor.Create(scope.TenantId, scope.ProjectId!, new ChannelId(channelId), scope.ActorId);
            await _repository.UpsertCursorAsync(cursor, ct);
        }

        advance(cursor);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task RequireMessageSequenceAsync(AuthorizedScope scope, Guid channelId, long sequence, CancellationToken ct)
    {
        if (sequence < 1)
            throw new ArgumentOutOfRangeException(nameof(sequence), "A delivery sequence starts at 1.");

        var messages = await _repository.ListMessagesAsync(scope.TenantId, new ChannelId(channelId), sequence - 1, 1, ct);
        if (messages.Count == 0 || messages[0].Sequence != sequence)
            throw new NotFoundException($"Message sequence {sequence} was not found on channel '{channelId}'.");
    }

    // --- ICampaignCoordinator ---

    public async Task<Guid> CreateAsync(AuthorizedScope scope, CampaignDraft draft, CancellationToken ct = default)
    {
        var baseline = await RequireProjectBaselineAsync(scope, draft.BaselineId, ct);
        await RequireCurrentPlanAsync(scope, baseline.Id.Value, ct);
        await RequireAllowedTextAsync(draft.Objective, ct);
        var targets = await RequirePinnedTargetsAsync(scope, draft.CodebaseTargetIds, ct);
        await EnsureCampaignCapacityAsync(scope, ct);

        var campaign = ExecutionCampaign.Create(
            scope.TenantId,
            scope.ProjectId!,
            baseline.Id.Value,
            draft.Objective,
            draft.ExecutionMode);
        var pins = targets.Select(target => CampaignCodebasePin.Pin(campaign.Id, target)).ToList();

        await _repository.AddCampaignAsync(campaign, ct);
        await _repository.AddCampaignPinsAsync(pins, ct);
        await RecordStepAsync(scope, "campaign.created", "ExecutionCampaign", campaign.Id.Value, campaign.Objective, null, ct);
        await _uow.SaveChangesAsync(ct);
        return campaign.Id.Value;
    }

    private async Task<List<CodebaseTarget>> RequirePinnedTargetsAsync(
        AuthorizedScope scope, IReadOnlyList<Guid>? targetIds, CancellationToken ct)
    {
        if (scope.ProjectId is null)
            throw new ArgumentException("A campaign requires a project.");

        var requested = new List<Guid>();
        var seen = new HashSet<Guid>();
        if (targetIds is not null)
        {
            foreach (var id in targetIds)
            {
                if (id == Guid.Empty || !seen.Add(id))
                    continue;
                requested.Add(id);
            }
        }

        if (requested.Count == 0)
            throw new ArgumentException("A campaign requires a pinned codebase commit.");

        var targets = new List<CodebaseTarget>(requested.Count);
        foreach (var id in requested)
        {
            var target = await _repository.GetCodebaseTargetByIdAsync(scope.TenantId, new CodebaseTargetId(id), ct);
            if (target is null || target.ProjectId != scope.ProjectId)
                throw new NotFoundException("Codebase target was not found within this project.");
            if (target.IsRetired)
                throw new ConflictException(
                    $"The repository pointer {target.RepositoryId} at {target.BaseCommitSha} is retired. Choose another one, or ask an Owner or Admin to restore it.");
            if (target.IsProposed)
                throw new ConflictException(
                    $"An agent added the repository pointer {target.RepositoryId} at {target.BaseCommitSha}, and it waits until an Owner or Admin accepts it on Source control.");
            if (string.IsNullOrWhiteSpace(target.BaseCommitSha))
                throw new ArgumentException("A codebase target is missing its pinned commit.");
            targets.Add(target);
        }

        return targets;
    }

    private async Task EnsureCampaignCapacityAsync(AuthorizedScope scope, CancellationToken ct)
    {
        if (_entitlements is null || scope.ProjectId is null)
            return;

        var tenantOpen = await _repository.CountOpenCampaignsAsync(scope.TenantId, null, ct);
        var tenantDecision = await _entitlements.EvaluateCapacityAsync(
            scope, "campaigns.concurrent", tenantOpen, 1, ct);
        if (tenantDecision.Outcome == "Blocked")
            throw new ConflictException(tenantDecision.Reason);

        var projectOpen = await _repository.CountOpenCampaignsAsync(scope.TenantId, scope.ProjectId, ct);
        var projectDecision = await _entitlements.EvaluateCapacityAsync(
            scope, "campaigns.concurrent.project", projectOpen, 1, ct);
        if (projectDecision.Outcome == "Blocked")
            throw new ConflictException(projectDecision.Reason);
    }

    public async Task<Decision> TransitionAsync(AuthorizedScope scope, Guid campaignId, TransitionCommand command, CancellationToken ct = default)
    {
        var campaign = await _repository.GetCampaignByIdAsync(scope.TenantId, new CampaignId(campaignId), ct);
        if (campaign is null || campaign.ProjectId != scope.ProjectId)
            throw new NotFoundException("Campaign not found.");
        if (command.TargetState == "Active")
            await RequireCurrentPlanAsync(scope, campaign.BaselineId, ct, campaign);
        await RequireAllowedTextAsync(command.Reason ?? string.Empty, ct);

        try
        {
            switch (command.TargetState)
            {
                case "Active":
                    campaign.Activate();
                    break;
                case "Suspended":
                    campaign.Suspend();
                    break;
                default:
                    return new Decision("Rejected", $"Unsupported target state: {command.TargetState}", "1.0");
            }
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }

        await RecordStepAsync(scope, campaign.Status == CampaignStatus.Active ? "campaign.started" : "campaign.stopped",
            "ExecutionCampaign", campaign.Id.Value, campaign.Objective, command.Reason, ct);
        await _uow.SaveChangesAsync(ct);
        return new Decision("Accepted", $"Campaign transitioned to {campaign.Status}", "1.0");
    }

    // --- ILeaseAuthority ---

    public async Task<LeaseView> AcquireAsync(AuthorizedScope scope, LeaseRequest request, CancellationToken ct = default)
    {
        if (LeaseScope.Problem(request.ResourceScope) is { } problem)
            throw new ArgumentException(problem);
        if (request.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new ArgumentException("expiresAt must be in the future.");
        // One after the other, so that two agents asking at the same moment do not both find the part free.
        return await _gate.RunAsync(scope.ProjectId!, token => TakeLeaseAsync(scope, request, token), ct);
    }

    private async Task<LeaseView> TakeLeaseAsync(AuthorizedScope scope, LeaseRequest request, CancellationToken ct)
    {
        var package = await RequireOpenPackageAsync(scope, request.WorkPackageId, "leased", ct);
        if (await _repository.IsTargetKilledAsync(scope.TenantId, scope.ProjectId, KillSwitchTargetType.Runtime, request.RuntimeId, ct) ||
            await _repository.IsTargetKilledAsync(scope.TenantId, scope.ProjectId, KillSwitchTargetType.AgentPrincipal, scope.ActorId.Value, ct))
            throw new ConflictException("This runtime or agent has been stopped by a kill switch and cannot take new work.");
        await RequireConnectedRuntimeAsync(scope, request.RuntimeId, ct);

        var existing = await _repository.GetOccupyingLeaseAsync(scope.TenantId, new WorkPackageId(request.WorkPackageId), request.ResourceScope, ct);
        if (existing != null)
        {
            if (existing.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                existing.Expire();
                await _uow.SaveChangesAsync(ct);
            }
            else if (existing.RuntimeId.Value == request.RuntimeId)
            {
                return Map(existing);
            }
            else
            {
                throw new ConflictException("Resource is already leased by another runtime.");
            }
        }
        await RefuseOverlapAsync(scope, package, request, ct);

        var lease = TaskLease.Acquire(
            scope.TenantId,
            scope.ProjectId!,
            new WorkPackageId(request.WorkPackageId),
            new RuntimeId(request.RuntimeId),
            request.ResourceScope,
            DateTimeOffset.UtcNow.Ticks, // Fencing token
            request.ExpiresAt - DateTimeOffset.UtcNow);

        var keys = new List<string>();
        foreach (var id in package.ScopeWorkItemIds)
            if (await _work.GetWorkItemAsync(scope.TenantId, scope.ProjectId!, new WorkItemId(id), ct) is { } item)
                keys.Add(item.Key);
        lease.WorksOn(LeaseBranches.NameFor(lease.Id, keys, package.Key));

        await _repository.AddLeaseAsync(lease, ct);
        await RecordStepAsync(scope, "lease.taken", "TaskLease", lease.Id.Value, package.Objective, lease.ResourceScope, ct);
        await _uow.SaveChangesAsync(ct);
        return Map(lease);
    }

    /// <summary>
    /// Rule 7 of docs/control-plane-rules.md: two agents never hold overlapping parts of the code. Every campaign that builds in the
    /// same repository counts. Work that was stopped or is finished does not: nobody can go on with it.
    /// </summary>
    private async Task RefuseOverlapAsync(AuthorizedScope scope, WorkPackage package, LeaseRequest request, CancellationToken ct)
    {
        var overlapping = (await _repository.ListActiveLeasesByProjectAsync(scope.TenantId, scope.ProjectId!, ct))
            .Where(lease => lease.RuntimeId.Value != request.RuntimeId && LeaseScope.Overlap(lease.ResourceScope, request.ResourceScope))
            .ToList();
        if (overlapping.Count == 0)
            return;

        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, scope.ProjectId!, ct);
        var held = (await _repository.ListWorkPackagesByIdsAsync(scope.TenantId, scope.ProjectId!, overlapping.Select(lease => lease.WorkPackageId).ToHashSet(), ct))
            .Where(work => work.IsOpen && plan.Holds(work))
            .ToDictionary(work => work.Id);
        var building = (await _repository.ListCampaignsByProjectAsync(scope.TenantId, scope.ProjectId!, ct))
            .Where(campaign => campaign.Status is CampaignStatus.Active or CampaignStatus.Proposed)
            .Select(campaign => campaign.Id)
            .ToHashSet();
        var repositories = (await _repository.ListPinsByCampaignsAsync(scope.TenantId, held.Values.Select(work => work.CampaignId).Append(package.CampaignId).Distinct().ToArray(), ct))
            .ToLookup(pin => pin.CampaignId, pin => $"{pin.Provider}:{pin.RepositoryId}".ToUpperInvariant());

        // A campaign from before R1-A does not say which repository it builds in, so it may be the same one.
        bool SameRepository(CampaignId other) =>
            !repositories[package.CampaignId].Any() || !repositories[other].Any() || repositories[package.CampaignId].Intersect(repositories[other]).Any();

        if (overlapping.FirstOrDefault(lease => held.TryGetValue(lease.WorkPackageId, out var work) && building.Contains(work.CampaignId) && SameRepository(work.CampaignId)) is { } taken)
            throw new ConflictException(
                $"Another agent holds {taken.ResourceScope} until {taken.ExpiresAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC, for \"{held[taken.WorkPackageId].Objective}\". " +
                "Choose files and folders outside it, or wait until it is free.");
    }

    public async Task<LeaseView> RenewAsync(
        AuthorizedScope scope,
        Guid leaseId,
        long expectedFence,
        DateTimeOffset expiresAt,
        Guid runtimeId,
        CancellationToken ct = default)
    {
        var lease = await _repository.GetLeaseByIdAsync(scope.TenantId, new LeaseId(leaseId), ct)
            ?? throw new NotFoundException("Lease not found.");

        if (lease.ProjectId != scope.ProjectId)
            throw new NotFoundException("Lease not found.");

        EnsureHoldingRuntime(lease, runtimeId);
        await RequireConnectedRuntimeAsync(scope, runtimeId, ct);

        if (expiresAt <= DateTimeOffset.UtcNow)
            throw new ArgumentException("expiresAt must be in the future.");

        // A lease cannot be kept alive on work the plan has moved away from; it is left to expire.
        await RequireOpenPackageAsync(scope, lease.WorkPackageId.Value, "continued", ct);

        try
        {
            lease.Renew(expectedFence, expiresAt);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }

        await _uow.SaveChangesAsync(ct);
        return Map(lease);
    }

    public async Task ReleaseAsync(
        AuthorizedScope scope,
        Guid leaseId,
        long expectedFence,
        Guid runtimeId,
        CancellationToken ct = default)
    {
        var lease = await _repository.GetLeaseByIdAsync(scope.TenantId, new LeaseId(leaseId), ct)
            ?? throw new NotFoundException("Lease not found.");

        if (lease.ProjectId != scope.ProjectId)
            throw new NotFoundException("Lease not found.");

        EnsureHoldingRuntime(lease, runtimeId);

        try
        {
            lease.Release(expectedFence);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }

        var released = await _repository.GetWorkPackageByIdAsync(scope.TenantId, lease.WorkPackageId, ct);
        await RecordStepAsync(scope, "lease.released", "TaskLease", lease.Id.Value, released?.Objective, lease.ResourceScope, ct);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task RequireConnectedRuntimeAsync(AuthorizedScope scope, Guid runtimeId, CancellationToken ct)
    {
        var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, new RuntimeId(runtimeId), ct)
            ?? throw new NotFoundException("Runtime was not found within this project.");
        if (runtime.ProjectId != scope.ProjectId)
            throw new NotFoundException("Runtime was not found within this project.");
        if (runtime.Status != RuntimeStatus.Connected)
            throw new ConflictException("The runtime is disconnected and cannot hold a lease.");
    }

    private static void EnsureHoldingRuntime(TaskLease lease, Guid runtimeId)
    {
        if (runtimeId == Guid.Empty || lease.RuntimeId.Value != runtimeId)
            throw new UnauthorizedTenantException(
                "Only the runtime that holds this lease can renew or release it.");
    }

    // --- IPlanBaselines ---

    public async Task<BaselineLockPreview> PreviewLockAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        var preview = await _planLock.PreviewAsync(scope.TenantId, scope.ProjectId!, ct);
        var (current, next) = await GetPlanVersionsAsync(scope.TenantId, scope.ProjectId!, ct);
        var drift = await BuildDriftAsync(scope.TenantId, scope.ProjectId!, preview, ct);
        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, scope.ProjectId!, ct);
        var advice = preview.CanLock
            ? await _versionChange.PreviewAsync(scope.TenantId, scope.ProjectId!, plan.Current, preview.Items.Select(item => item.RevisionId.Value).ToList(), ct)
            : null;
        return new BaselineLockPreview(preview.CanLock, preview.Items, preview.Blockers, current, next, drift, plan.Current?.Label, advice);
    }

    public async Task<Guid> LockAsync(AuthorizedScope scope, BaselineDraft draft, CancellationToken ct = default)
    {
        // Locking freezes what every agent builds against, so only a project Owner or Admin may do it.
        await Lifecycle.ProjectWorkAuthorization.EnsureMemberAsync(
            _memberships, scope.TenantId, scope.ProjectId!, scope.ActorId, reviewerOnly: true, ct);

        // Whoever does not say which kind it is gets the careful one.
        if (!Enum.TryParse<PlanVersionKind>(draft.Kind ?? nameof(PlanVersionKind.Major), ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            throw new ArgumentException("kind must be Minor or Major.", nameof(draft));

        // The server decides what the approved plan is: the current revision of every outline item,
        // each reviewed by a human. Nothing unapproved, stale or from another project can be locked
        // (MCO-BR-01, MCO-BR-10).
        var preview = await _planLock.PreviewAsync(scope.TenantId, scope.ProjectId!, ct);
        if (!preview.CanLock)
            throw new ConflictException(preview.Describe());

        var (_, nextVersion) = await GetPlanVersionsAsync(scope.TenantId, scope.ProjectId!, ct);
        if (draft.ExpectedPlanVersion != nextVersion)
            throw new ConflictException(
                $"Expected plan version {nextVersion}, but the request supplied {draft.ExpectedPlanVersion}. Another baseline may have been locked; refresh the lock preview and try again.");

        var approved = preview.Items.Select(i => i.RevisionId.Value).ToList();

        // A caller that names revisions is asserting "this is the plan I reviewed". If the plan moved on
        // since then (new revision, new item, changed approval) refuse rather than lock something else.
        if (draft.ApprovedRevisions is { Count: > 0 })
        {
            var supplied = draft.ApprovedRevisions
                .Where(r => r.RevisionId is not null)
                .Select(r => r.RevisionId!.Value)
                .ToHashSet();
            if (supplied.Count != draft.ApprovedRevisions.Count || !supplied.SetEquals(approved))
                throw new ConflictException(
                    "The supplied revisions are not exactly the current approved plan. The plan may have changed since it was reviewed; review it again before locking.");
        }

        var priorBaselines = await _repository.ListBaselinesByProjectAsync(
            scope.TenantId,
            scope.ProjectId!,
            ct);
        var predecessor = priorBaselines
            .OrderByDescending(candidate => candidate.ExpectedPlanVersion)
            .FirstOrDefault();
        var (major, minor) = predecessor?.Next(kind) ?? (1, 0);
        var baseline = PlanBaseline.Lock(
            scope.TenantId,
            scope.ProjectId!,
            draft.Goal,
            approved,
            draft.Dependencies,
            draft.AcceptanceCriteria,
            nextVersion,
            major,
            minor);
        var manifest = await BuildBaselineManifestAsync(
            baseline,
            preview,
            draft,
            predecessor?.Id,
            ct);
        var baselineEvent = ProjectEvent.Record(
            scope.TenantId,
            scope.ProjectId!,
            "plan.baseline.locked",
            "1.0",
            scope.ActorId,
            scope.Purpose,
            baseline.CreatedAt,
            baseline.Id,
            inputs: manifest.ApprovedRevisions
                .Select(reference => ProjectResourceRef.Local(
                    ProjectResourceKind.KnowledgeItem,
                    reference.ItemId,
                    reference.RevisionId))
                .ToArray(),
            outputs:
            [
                ProjectResourceRef.Local(
                    ProjectResourceKind.PlanBaseline,
                    baseline.Id.Value),
            ],
            metadata: new Dictionary<string, string>
            {
                ["manifestChecksum"] = manifest.ManifestChecksum,
                ["planVersion"] = nextVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["schemaVersion"] = manifest.ManifestSchemaVersion,
                ["status"] = "locked",
            },
            correlationId: scope.CorrelationId,
            idempotencyKey: $"plan-baseline:{baseline.Id.Value:D}",
            reason: draft.Goal,
            authorizationContext: $"purpose:{scope.Purpose};required-role:owner-or-admin");

        await _repository.AddBaselineAsync(baseline, ct);
        await _baselineManifests.AddAsync(manifest, ct);
        await _projectEvents.AddAsync(baselineEvent, ct);

        // A version with the same knowledge leaves running work in place. When the revisions differ, the work the change does not
        // reach goes on where it is, and a campaign stops once none of its work goes on.
        var sameKnowledge = predecessor is not null
            && PlanRevisionSets.Equal(predecessor.ApprovedRevisionIds, approved);
        var outcome = predecessor is null || sameKnowledge
            ? new PlanVersionOutcome(new HashSet<CampaignId>(), 0, 0, 0)
            : await _versionChange.ApplyAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, baseline, predecessor, kind, ct);
        var suspended = sameKnowledge
            ? 0
            : await SuspendCampaignsAsync(scope.TenantId, scope.ProjectId!, campaign => outcome.Campaigns.Contains(campaign.Id), ct);

        await _audit.AddAsync(
            AuditRecord.Record(
                scope.TenantId,
                scope.ActorId,
                "plan.baseline.locked",
                "PlanBaseline",
                baseline.Id.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = scope.ProjectId!.Value,
                    goal = draft.Goal,
                    planVersion = nextVersion,
                    version = baseline.Label,
                    kind = kind.ToString(),
                    revisionCount = approved.Count,
                    revisionIds = approved,
                    goesOn = outcome.GoesOn,
                    readsAgain = outcome.ReadsAgain,
                    stops = outcome.Stops,
                    knowledgeUnchanged = sameKnowledge,
                }),
                scope.CorrelationId),
            ct);

        await _uow.SaveChangesAsync(ct);

        if (suspended > 0)
        {
            await _audit.AddAsync(
                AuditRecord.Record(
                    scope.TenantId,
                    scope.ActorId,
                    "plan.campaigns.suspended_for_rebase",
                    "ExecutionCampaign",
                    baseline.Id.Value.ToString(),
                    JsonSerializer.Serialize(new { projectId = scope.ProjectId!.Value, suspended, newBaselineId = baseline.Id.Value, planVersion = nextVersion }),
                    scope.CorrelationId),
                ct);
            await _uow.SaveChangesAsync(ct);
        }

        return baseline.Id.Value;
    }

    public async Task<ExportManifest> DescribeAsync(AuthorizedScope scope, Guid baselineId, CancellationToken ct = default)
    {
        var baseline = await RequireProjectBaselineAsync(scope, baselineId, ct);
        var manifest = await _baselineManifests.GetByIdAsync(
            scope.TenantId,
            scope.ProjectId!,
            baseline.Id,
            ct);

        if (manifest is not null)
        {
            return new ExportManifest(
                scope.TenantId.Value,
                manifest.ManifestSchemaVersion,
                manifest.CreatedAt,
                manifest.ApprovedRevisions
                    .Select(reference => new ResourceRef(reference.ItemId, reference.RevisionId))
                    .ToList(),
                [manifest.ManifestChecksum]);
        }

        return new ExportManifest(
            scope.TenantId.Value,
            "1.0",
            baseline.CreatedAt,
            baseline.ApprovedRevisionIds.Select(id => new ResourceRef(Guid.Empty, id)).ToList(),
            new List<string>());
    }

    public async Task<IReadOnlyList<BaselineSummary>> ListBaselinesAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        var baselines = await _repository.ListBaselinesByProjectAsync(scope.TenantId, scope.ProjectId!, ct);
        return baselines
            .Select(b => new BaselineSummary(b.Id.Value, b.Goal, b.ExpectedPlanVersion, b.ApprovedRevisionIds.Count, b.CreatedAt, b.Label))
            .ToList();
    }

    public async Task<int> SuspendDriftedCampaignsAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        await Lifecycle.ProjectWorkAuthorization.EnsureMemberAsync(
            _memberships, scope.TenantId, scope.ProjectId!, scope.ActorId, reviewerOnly: true, ct);

        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, scope.ProjectId!, ct);
        if (plan.Current is null)
            return 0;

        var work = await _repository.ListWorkPackagesByProjectAsync(scope.TenantId, scope.ProjectId!, ct);
        var suspended = await SuspendCampaignsAsync(scope.TenantId, scope.ProjectId!, campaign => plan.Holds(campaign, work), ct);
        if (suspended > 0)
            await _uow.SaveChangesAsync(ct);
        return suspended;
    }

    private async Task<PlanBaseline> RequireProjectBaselineAsync(AuthorizedScope scope, Guid baselineId, CancellationToken ct)
    {
        var baseline = await _repository.GetBaselineByIdAsync(scope.TenantId, new BaselineId(baselineId), ct)
            ?? throw new NotFoundException("Baseline not found.");
        if (baseline.ProjectId != scope.ProjectId)
            throw new NotFoundException("Baseline was not found within this project.");
        return baseline;
    }

    /// <summary>
    /// Rule 4 of docs/control-plane-rules.md: nothing starts, or starts again, on a plan version that a newer one replaced.
    /// An older version that froze the same revisions says the same, so work on it may go on. A campaign that still has work a lock
    /// let go on may start again, for that work.
    /// </summary>
    private async Task RequireCurrentPlanAsync(AuthorizedScope scope, Guid baselineId, CancellationToken ct, ExecutionCampaign? campaign = null)
    {
        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, scope.ProjectId!, ct);
        if (plan.Current is not { } current || plan.Serves(baselineId))
            return;
        if (campaign is not null && plan.Holds(campaign, await _repository.ListWorkPackagesByProjectAsync(scope.TenantId, scope.ProjectId!, ct)))
            return;

        var old = await _repository.GetBaselineByIdAsync(scope.TenantId, new BaselineId(baselineId), ct);
        throw new ConflictException(
            $"Plan version {old?.Label ?? "?"} was replaced by version {current.Label}, so no work can start on it. " +
            $"Start a campaign on version {current.Label}, or decide on Plan versions what happens to the work that was stopped.");
    }

    private async Task<(int Current, int Next)> GetPlanVersionsAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct)
    {
        var baselines = await _repository.ListBaselinesByProjectAsync(tenantId, projectId, ct);
        var current = baselines.Count == 0 ? 0 : baselines.Max(b => b.ExpectedPlanVersion);
        return (current, current + 1);
    }

    private async Task<PlanBaselineV2> BuildBaselineManifestAsync(
        PlanBaseline baseline,
        PlanLockPreview preview,
        BaselineDraft draft,
        BaselineId? predecessorBaselineId,
        CancellationToken ct)
    {
        var project = await _projects.GetByIdAsync(baseline.TenantId, baseline.ProjectId, ct)
            ?? throw new NotFoundException("Project not found while building the baseline manifest.");
        var lifecycleProfile = await _lifecycleProfiles.GetByIdAsync(
            baseline.TenantId,
            project.LifecycleProfileId,
            ct)
            ?? throw new ConflictException("The project's lifecycle profile is unavailable.");

        var revisions = new List<BaselineRevisionRef>();
        var bindings = new List<BaselineSpecificationBinding>();
        var criteria = new List<BaselineCriterionRef>();
        foreach (var locked in preview.Items)
        {
            var item = await _knowledge.GetByIdAsync(baseline.TenantId, locked.ItemId, ct)
                ?? throw new ConflictException($"Plan item '{locked.Key}' disappeared while the baseline was being locked.");
            if (item.ProjectId != baseline.ProjectId || item.CurrentRevisionId != locked.RevisionId)
                throw new ConflictException($"Plan item '{locked.Key}' changed while the baseline was being locked.");

            revisions.Add(new BaselineRevisionRef(
                locked.ItemId.Value,
                locked.RevisionId.Value,
                locked.TypeId,
                item.SchemaVersion,
                revisions.Count));

            if (IsRequirementType(locked.TypeId))
                criteria.Add(new BaselineCriterionRef(
                    locked.ItemId.Value,
                    locked.RevisionId.Value,
                    criteria.Count));

            if (!string.Equals(locked.TypeId, SpecDecisionJson.TypeId, StringComparison.Ordinal))
                continue;

            var revision = await _revisions.GetByIdAsync(baseline.TenantId, locked.RevisionId, ct);
            var decision = revision is null ? null : SpecDecisionJson.TryParse(revision.Content, out _);
            if (revision is not null && decision is not null)
            {
                bindings.Add(new BaselineSpecificationBinding(
                    decision.Topic,
                    locked.ItemId.Value,
                    locked.RevisionId.Value,
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revision.Content)))
                        .ToLowerInvariant(),
                    bindings.Count));
            }
        }

        var approvedItemIds = revisions.Select(reference => reference.ItemId).ToHashSet();
        var semanticEdges = (await _relationships.ListByProjectAsync(
                baseline.TenantId,
                baseline.ProjectId,
                ct))
            .Where(relationship =>
                relationship.Status == RelationshipStatus.Active &&
                approvedItemIds.Contains(relationship.SourceItemId.Value) &&
                approvedItemIds.Contains(relationship.TargetItemId.Value))
            .Select((relationship, position) => new BaselineSemanticEdge(
                relationship.Id.Value,
                relationship.SourceItemId.Value,
                relationship.TargetItemId.Value,
                relationship.RelationTypeCode,
                position))
            .ToArray();

        var dependencyGraph = new List<BaselineDependencyEdge>();
        var outline = await _plans.ListNodesAsync(baseline.TenantId, baseline.ProjectId, ct);
        foreach (var node in outline.Where(node => node.ParentItemId is not null))
        {
            dependencyGraph.Add(new BaselineDependencyEdge(
                ProjectResourceKind.KnowledgeItem,
                node.ParentItemId!.Value.ToString("D"),
                ProjectResourceKind.KnowledgeItem,
                node.ItemId.Value.ToString("D"),
                "contains",
                dependencyGraph.Count));
        }

        var workLinks = await _plans.ListLinksAsync(baseline.TenantId, baseline.ProjectId, ct);
        foreach (var link in workLinks.Where(link => approvedItemIds.Contains(link.KnowledgeItemId.Value)))
        {
            dependencyGraph.Add(new BaselineDependencyEdge(
                ProjectResourceKind.WorkItem,
                link.WorkItemId.Value.ToString("D"),
                ProjectResourceKind.KnowledgeRevision,
                link.RevisionId.Value.ToString("D"),
                "implements",
                dependencyGraph.Count));
        }

        var workDependencies = await _work.ListDependenciesAsync(baseline.TenantId, baseline.ProjectId, ct);
        foreach (var dependency in workDependencies)
        {
            dependencyGraph.Add(new BaselineDependencyEdge(
                ProjectResourceKind.WorkItem,
                dependency.WorkItemId.Value.ToString("D"),
                ProjectResourceKind.WorkItem,
                dependency.DependsOnId.Value.ToString("D"),
                "depends_on",
                dependencyGraph.Count));
        }

        foreach (var dependencyId in draft.Dependencies)
        {
            dependencyGraph.Add(new BaselineDependencyEdge(
                ProjectResourceKind.PlanBaseline,
                baseline.Id.Value.ToString("D"),
                ProjectResourceKind.ExternalReference,
                dependencyId.ToString("D"),
                "declares_dependency",
                dependencyGraph.Count));
        }

        return PlanBaselineV2.CreateExact(
            baseline.Id,
            baseline.TenantId,
            baseline.ProjectId,
            revisions,
            semanticEdges,
            bindings,
            criteria,
            dependencyGraph,
            draft.AcceptanceCriteria,
            lifecycleProfile.Id.Value,
            lifecycleProfile.Version,
            "baseline-policy/2.0",
            predecessorBaselineId);
    }

    private static bool IsRequirementType(string typeId) =>
        typeId.StartsWith("requirements.", StringComparison.Ordinal) ||
        typeId is "plan.requirement" or "plan.constraint";

    /// <summary>
    /// Compares the living approved plan with the last locked baseline item by item. A baseline only
    /// stores revision ids, so each one is resolved back to its knowledge item: an item present in both
    /// with a different revision is "changed", one only in the living plan is "added", and one only in
    /// the baseline is "removed" (or "changed" when it is still in the outline but awaiting review).
    /// </summary>
    private async Task<PlanDriftReport> BuildDriftAsync(
        TenantId tenantId,
        ProjectId projectId,
        PlanLockPreview preview,
        CancellationToken ct)
    {
        var baselines = await _repository.ListBaselinesByProjectAsync(tenantId, projectId, ct);
        var last = baselines.FirstOrDefault();
        var campaigns = await _repository.ListCampaignsByProjectAsync(tenantId, projectId, ct);
        var plan = await _versionChange.ReadPlanAsync(tenantId, projectId, ct);
        var work = await _repository.ListWorkPackagesByProjectAsync(tenantId, projectId, ct);
        var activeOnPrior = campaigns
            .Where(c => c.Status is CampaignStatus.Active or CampaignStatus.Proposed && !plan.Holds(c, work))
            .Select(c => c.Id.Value)
            .ToArray();

        // A work item counts as stale only if its newest pin for an item is behind that item's current revision.
        var staleLinks = new List<string>();
        var newestPins = (await _plans.ListLinksAsync(tenantId, projectId, ct))
            .GroupBy(l => (l.WorkItemId, l.KnowledgeItemId))
            .Select(g => g.OrderByDescending(l => l.CreatedAt).First());
        foreach (var link in newestPins)
        {
            var item = await _knowledge.GetByIdAsync(tenantId, link.KnowledgeItemId, ct);
            if (item is null || item.ProjectId != projectId)
                continue;
            if (item.CurrentRevisionId is { } current && current != link.RevisionId)
                staleLinks.Add($"{item.Key}→work");
        }
        staleLinks = staleLinks.Distinct(StringComparer.Ordinal).ToList();

        var living = preview.Items.ToDictionary(i => i.ItemId, i => i);

        if (last is null)
        {
            return new PlanDriftReport(
                HasDrift: living.Count > 0 || staleLinks.Count > 0,
                LastBaselineId: null,
                LastPlanVersion: null,
                AddedKeys: living.Values.Select(i => i.Key).OrderBy(k => k, StringComparer.Ordinal).ToList(),
                RemovedKeys: Array.Empty<string>(),
                ChangedKeys: Array.Empty<string>(),
                StaleWorkLinkKeys: staleLinks,
                ActiveCampaignIdsOnPriorBaselines: activeOnPrior);
        }

        // Resolve each locked revision to the item it belongs to.
        var locked = new Dictionary<KnowledgeItemId, Guid>();
        var unresolved = new List<string>();
        foreach (var revisionId in last.ApprovedRevisionIds)
        {
            var revision = await _revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(revisionId), ct);
            if (revision is null)
                unresolved.Add(revisionId.ToString("N")[..8]);
            else
                locked[revision.KnowledgeItemId] = revisionId;
        }

        var added = new List<string>();
        var changed = new List<string>();
        var removed = new List<string>(unresolved);

        foreach (var (itemId, entry) in living)
        {
            if (!locked.TryGetValue(itemId, out var lockedRevision))
                added.Add(entry.Key);
            else if (lockedRevision != entry.RevisionId.Value)
                changed.Add(entry.Key);
        }

        foreach (var itemId in locked.Keys.Where(id => !living.ContainsKey(id)))
        {
            var item = await _knowledge.GetByIdAsync(tenantId, itemId, ct);
            var stillInOutline = item is not null && await _plans.GetNodeAsync(tenantId, projectId, itemId, ct) is not null;
            if (stillInOutline)
                changed.Add(item!.Key); // edited and awaiting review, so not part of the approved set right now
            else
                removed.Add(item?.Key ?? itemId.Value.ToString("N")[..8]);
        }

        static List<string> Sorted(List<string> keys) => keys.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        added = Sorted(added);
        changed = Sorted(changed);
        removed = Sorted(removed);

        var hasDrift = added.Count > 0 || changed.Count > 0 || removed.Count > 0
            || staleLinks.Count > 0 || activeOnPrior.Length > 0;

        return new PlanDriftReport(
            hasDrift,
            last.Id.Value,
            last.ExpectedPlanVersion,
            added,
            removed,
            changed,
            staleLinks,
            activeOnPrior);
    }

    private async Task<int> SuspendCampaignsAsync(
        TenantId tenantId,
        ProjectId projectId,
        Func<ExecutionCampaign, bool> goesOn,
        CancellationToken ct)
    {
        var campaigns = await _repository.ListCampaignsByProjectAsync(tenantId, projectId, ct);
        var count = 0;
        foreach (var campaign in campaigns)
        {
            // Campaigns not yet started are frozen too; otherwise work could still begin on an old plan version.
            if (campaign.Status is not (CampaignStatus.Active or CampaignStatus.Proposed) || goesOn(campaign))
                continue;
            campaign.Suspend();
            count++;
        }

        return count;
    }

    private async Task<IReadOnlyList<ApprovedRevisionDrift>> ApprovedDriftAsync(
        TenantId tenantId,
        ProjectId projectId,
        PlanBaseline current,
        CancellationToken ct)
    {
        var locked = new Dictionary<KnowledgeItemId, Guid>();
        foreach (var revisionId in current.ApprovedRevisionIds)
        {
            var revision = await _revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(revisionId), ct);
            if (revision is not null)
                locked[revision.KnowledgeItemId] = revisionId;
        }

        var drifts = new List<ApprovedRevisionDrift>();
        foreach (var node in await _plans.ListNodesAsync(tenantId, projectId, ct))
        {
            var item = await _knowledge.GetByIdAsync(tenantId, node.ItemId, ct);
            if (item is null || item.ReviewState != ReviewState.Reviewed || item.CurrentRevisionId is not { } approved)
                continue;
            if (locked.TryGetValue(item.Id, out var lockedRevision) && lockedRevision == approved.Value)
                continue;
            if (!locked.ContainsKey(item.Id) && !current.ApprovedRevisionIds.Contains(approved.Value))
            {
                drifts.Add(new ApprovedRevisionDrift(item.Id.Value, item.Key, Guid.Empty, approved.Value));
                continue;
            }

            if (locked.TryGetValue(item.Id, out lockedRevision) && lockedRevision != approved.Value)
                drifts.Add(new ApprovedRevisionDrift(item.Id.Value, item.Key, lockedRevision, approved.Value));
        }

        return drifts;
    }

    private async Task<IReadOnlyList<ApprovedRevisionDrift>> PackageDriftAsync(
        AuthorizedScope scope,
        WorkPackage package,
        CancellationToken ct)
    {
        var drifts = new List<ApprovedRevisionDrift>();
        foreach (var revisionId in package.ScopeRevisionIds)
        {
            var revision = await _revisions.GetByIdAsync(scope.TenantId, new KnowledgeRevisionId(revisionId), ct);
            if (revision is null)
                continue;
            var item = await _knowledge.GetByIdAsync(scope.TenantId, revision.KnowledgeItemId, ct);
            if (item is null || item.ProjectId != scope.ProjectId || item.ReviewState != ReviewState.Reviewed)
                continue;
            if (item.CurrentRevisionId is not { } approved || approved.Value == revisionId)
                continue;
            drifts.Add(new ApprovedRevisionDrift(item.Id.Value, item.Key, revisionId, approved.Value));
        }

        return drifts;
    }

    // --- ICodebaseRegistry ---

    public async Task<Guid> RegisterAsync(AuthorizedScope scope, string provider, string repositoryId, string targetBranch, string baseCommitSha, CancellationToken ct = default)
    {
        var target = await FindOrRegisterAsync(scope, scope.ActorId, provider, repositoryId, targetBranch, baseCommitSha, ct);
        return target.IsRetired
            ? throw new ConflictException(
                $"The repository pointer {target.RepositoryId} at {target.BaseCommitSha} was retired by an Owner or Admin. They can restore it, or register a newer commit instead.")
            : target.Id.Value;
    }

    public async Task<Guid?> RegisterUnlessRetiredAsync(AuthorizedScope scope, PrincipalId proposedBy, string provider, string repositoryId, string targetBranch, string baseCommitSha, CancellationToken ct = default)
    {
        var target = await FindOrRegisterAsync(scope, proposedBy, provider, repositoryId, targetBranch, baseCommitSha, ct);
        return target.IsRetired ? null : target.Id.Value;
    }

    private async Task<CodebaseTarget> FindOrRegisterAsync(AuthorizedScope scope, PrincipalId addedBy, string provider, string repositoryId, string targetBranch, string baseCommitSha, CancellationToken ct)
    {
        // Validate reference shape through the provider adapter when the registered provider matches;
        // always persist only identifiers/SHAs, never source content.
        if (scope.ProjectId is null)
            throw new ArgumentException("Codebase targets require a project scope.");
        if (string.IsNullOrWhiteSpace(provider))
            throw new ArgumentException("Provider is required.", nameof(provider));

        var normalizedProvider = provider.Trim().ToLowerInvariant();
        var resolvedProvider = normalizedProvider;
        var resolvedRepo = repositoryId;
        var resolvedBranch = targetBranch;
        var resolvedSha = baseCommitSha;

        if (string.Equals(normalizedProvider, _git.Provider, StringComparison.OrdinalIgnoreCase))
        {
            var resolved = await _git.ResolveAsync(repositoryId, targetBranch, baseCommitSha, ct);
            resolvedProvider = resolved.Provider;
            resolvedRepo = resolved.RepositoryId;
            resolvedBranch = resolved.TargetBranch;
            resolvedSha = resolved.BaseCommitSha;
        }
        else
        {
            RejectUnsafeRepositoryIdentity(repositoryId, targetBranch, baseCommitSha);
            if (string.IsNullOrWhiteSpace(repositoryId) || string.IsNullOrWhiteSpace(targetBranch) || string.IsNullOrWhiteSpace(baseCommitSha))
                throw new ArgumentException("Provider, repositoryId, targetBranch and baseCommitSha are required.");
        }

        var existing = await _repository.FindCodebaseTargetAsync(
            scope.TenantId, scope.ProjectId, resolvedProvider, resolvedRepo, resolvedBranch, resolvedSha, ct);
        if (existing is not null)
            return existing;

        var target = CodebaseTarget.Register(
            scope.TenantId,
            scope.ProjectId,
            resolvedProvider,
            resolvedRepo,
            resolvedBranch,
            resolvedSha);

        if (await _rules.ForPointerOfAsync(scope.TenantId, scope.ProjectId, addedBy, ct) is { } mode)
            target.AddedBy(addedBy, mode);

        // The first pointer of a repository is its primary one. Later ones wait until an Owner or Admin chooses them.
        var known = await _repository.ListCodebaseTargetsByProjectAsync(scope.TenantId, scope.ProjectId, ct);
        if (!target.IsProposed && !known.Any(other => other.IsPrimary && other.IsSameRepositoryAs(resolvedProvider, resolvedRepo)))
            target.MakePrimary();

        await _repository.AddCodebaseTargetAsync(target, ct);
        await _uow.SaveChangesAsync(ct);
        return target;
    }

    public async Task<IReadOnlyList<CodebaseTargetView>> ListAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        return (await ListWithRetiredAsync(scope, ct)).Where(target => target.State == nameof(CodebaseTargetState.Accepted)).ToArray();
    }

    public async Task<IReadOnlyList<CodebaseTargetView>> ListWithRetiredAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        if (scope.ProjectId is null)
            throw new ArgumentException("Codebase targets require a project scope.");
        var targets = await _repository.ListCodebaseTargetsByProjectAsync(scope.TenantId, scope.ProjectId, ct);
        return targets.Select(RepositoryPointers.View).ToArray();
    }

    private static void RejectUnsafeRepositoryIdentity(string repositoryId, string targetBranch, string baseCommitSha)
    {
        if (string.IsNullOrWhiteSpace(repositoryId) ||
            repositoryId.Contains('\\', StringComparison.Ordinal) ||
            repositoryId.StartsWith('/') ||
            repositoryId.StartsWith('.') ||
            repositoryId.Contains("..", StringComparison.Ordinal) ||
            repositoryId.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
            HasEmbeddedCredentials(repositoryId))
        {
            throw new ArgumentException(
                "Repository identity must be a host pointer (owner/name or remote URL), never a local path, file URL, or credentialed URL.");
        }

        if (string.IsNullOrWhiteSpace(targetBranch) || targetBranch.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("Target branch is required and cannot contain path traversal.");
        if (string.IsNullOrWhiteSpace(baseCommitSha))
            throw new ArgumentException("Base commit SHA is required.");
    }

    private static bool HasEmbeddedCredentials(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return value.Contains("://", StringComparison.Ordinal) && value.Contains('@');
        return !string.IsNullOrEmpty(uri.UserInfo) &&
               !string.Equals(uri.UserInfo, "git", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<Guid> RecordChangeSetAsync(AuthorizedScope scope, ChangeSetDraft draft, CancellationToken ct = default)
    {
        var package = await RequireOpenPackageAsync(scope, draft.WorkPackageId, "submitted", ct);
        // Rule 7 of docs/control-plane-rules.md. People hold no leases, and may record a commit for an agent that cannot.
        if (!await IsPersonAsync(scope, ct) && !await ActorHeldLeaseAsync(scope, package.Id, ct, stillHolds: true))
            throw new ConflictException(
                "Only the agent that holds a lease on this work package can record commits for it. Take the lease with request_assignment first, then record the commit.");
        await RequireCampaignRepositoryAsync(scope, package, draft.CodebaseTargetId, ct);
        await RequireReferenceOnlyAsync(draft, ct);

        var changeSet = ChangeSet.Record(
            scope.TenantId,
            scope.ProjectId!,
            new WorkPackageId(draft.WorkPackageId),
            new CodebaseTargetId(draft.CodebaseTargetId),
            draft.ProviderRef.Trim(),
            draft.CommitSha.Trim(),
            draft.ChangedPathMetadata ?? []);
        // Agents push first and report afterwards, so GitHub has often told about this commit already.
        if ((await _repository.ListChangeSetsOfPackageAsync(scope.TenantId, scope.ProjectId!, changeSet.WorkPackageId, ct))
            .FirstOrDefault(known => known.Origin == ChangeSetOrigin.GitHub && changeSet.IsCommit(known.CommitSha)) is { } pushed)
            changeSet.SeenOnGitHub(pushed.RecordedAt);

        await _repository.AddChangeSetAsync(changeSet, ct);
        await RecordStepAsync(scope, "change_set.recorded", "ChangeSet", changeSet.Id.Value, package.Objective, $"Commit {ShortSha(changeSet)}", ct);
        await _uow.SaveChangesAsync(ct);
        return changeSet.Id.Value;
    }

    /// <summary>A commit belongs to a repository the campaign builds in: one it is pinned to, at any branch or commit.</summary>
    private async Task RequireCampaignRepositoryAsync(AuthorizedScope scope, WorkPackage package, Guid targetId, CancellationToken ct)
    {
        var target = await _repository.GetCodebaseTargetByIdAsync(scope.TenantId, new CodebaseTargetId(targetId), ct);
        if (target is null || target.ProjectId != scope.ProjectId)
            throw new NotFoundException("Codebase target was not found within this project.");

        // Campaigns from before R1-A have no pins. For those, any repository of the project will do.
        var pins = await _repository.ListPinsByCampaignsAsync(scope.TenantId, [package.CampaignId], ct);
        if (pins.Count > 0 && !pins.Any(pin =>
                pin.TargetId == target.Id ||
                (string.Equals(pin.Provider, target.Provider, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(pin.RepositoryId, target.RepositoryId, StringComparison.OrdinalIgnoreCase))))
            throw new ConflictException(
                $"The campaign of this work does not build in {target.RepositoryId}. It is pinned to {string.Join(", ", pins.Select(pin => pin.RepositoryId).Distinct(StringComparer.OrdinalIgnoreCase))}.");
    }

    /// <summary>Rule 13 of docs/control-plane-rules.md: a change set names a commit and its files, and never carries what is in them.</summary>
    private async Task RequireReferenceOnlyAsync(ChangeSetDraft draft, CancellationToken ct)
    {
        if (draft.CommitSha?.Trim() is not { Length: >= 7 and <= 64 } sha || !sha.All(char.IsAsciiHexDigit))
            throw new ArgumentException("commitSha must be the id of a git commit: 7 to 64 characters, 0-9 and a-f.");
        if (string.IsNullOrWhiteSpace(draft.ProviderRef))
            throw new ArgumentException("providerRef must say where the change is, for example github:pr/42.");

        var texts = (draft.ChangedPathMetadata ?? []).Prepend(draft.ProviderRef).ToArray();
        if (texts.Any(text => text is null || text.Any(char.IsControl)))
            throw new ArgumentException("providerRef and every changed path must be one line: a reference or the name of a file, never its content.");

        var inspection = await _inspector.InspectAsync(string.Empty, "text/plain", System.Text.Encoding.UTF8.GetBytes(string.Join('\n', texts)), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException(
                "The change set was rejected by the content policy. Send the commit and the names of the changed files; never source code or secrets.",
                inspection.Reasons);
    }

    // --- IProjectMcpDirectory ---

    public Task<string> GetServiceRefAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        // Return the standard MCP RPC endpoint for the project
        var endpoint = $"/tenants/{scope.TenantId.Value}/projects/{scope.ProjectId!.Value}/mcp/rpc";
        return Task.FromResult(endpoint);
    }

    public Task<IReadOnlyList<string>> DiscoverCapabilitiesAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        // For MVP, return a fixed set of coordination capabilities
        var capabilities = new List<string>
        {
            "coordination.channels.v1",
            "coordination.campaigns.v1",
            "coordination.leases.v1",
            "coordination.codebase.v1"
        };
        return Task.FromResult<IReadOnlyList<string>>(capabilities);
    }

    // --- IParticipationScheduler ---

    public async Task<Guid> OfferAsync(AuthorizedScope scope, OfferDraft offer, CancellationToken ct = default)
    {
        var campaign = await _repository.GetCampaignByIdAsync(scope.TenantId, new CampaignId(offer.CampaignId), ct)
            ?? throw new NotFoundException("Campaign not found.");
        if (campaign.ProjectId != scope.ProjectId)
            throw new NotFoundException("Campaign was not found within this project.");
        var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, new RuntimeId(offer.RuntimeId), ct)
            ?? throw new NotFoundException("Runtime not found.");
        if (runtime.ProjectId != scope.ProjectId)
            throw new NotFoundException("Runtime was not found within this project.");

        var participationOffer = ParticipationOffer.Create(
            scope.TenantId,
            scope.ProjectId!,
            new CampaignId(offer.CampaignId),
            new RuntimeId(offer.RuntimeId),
            offer.Capabilities,
            offer.AvailableUntil);

        await _repository.AddOfferAsync(participationOffer, ct);
        await _uow.SaveChangesAsync(ct);
        return participationOffer.Id.Value;
    }

    public async Task<Decision> DecideAsync(AuthorizedScope scope, Guid offerId, bool accept, CancellationToken ct = default)
    {
        var offer = await _repository.GetOfferByIdAsync(scope.TenantId, new ParticipationOfferId(offerId), ct)
            ?? throw new NotFoundException("Offer not found.");
        if (offer.ProjectId != scope.ProjectId)
            throw new NotFoundException("Offer not found.");
        // An offer is made to one runtime. Its own agent answers it, or a person does.
        if (!await IsPersonAsync(scope, ct) &&
            (await _repository.GetRuntimeByIdAsync(scope.TenantId, offer.RuntimeId, ct))?.PrincipalId != scope.ActorId)
            throw new UnauthorizedTenantException("This offer was made to another agent. Only that agent or a person can answer it.");

        try
        {
            offer.Decide(accept, null);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }
        await RecordStepAsync(scope, offer.Status == ParticipationOfferStatus.Accepted ? "agent.offer.accepted" : "agent.offer.declined",
            "ParticipationOffer", offer.Id.Value, (await _repository.GetCampaignByIdAsync(scope.TenantId, offer.CampaignId, ct))?.Objective, null, ct);
        await _uow.SaveChangesAsync(ct);

        return new Decision(
            offer.Status.ToString(),
            offer.Reason ?? "No reason provided",
            "1.0");
    }

    public async Task<Guid> CreatePackageAsync(AuthorizedScope scope, PackageDraft draft, CancellationToken ct = default)
    {
        var campaign = await _repository.GetCampaignByIdAsync(scope.TenantId, new CampaignId(draft.CampaignId), ct)
            ?? throw new NotFoundException("Campaign not found.");
        if (campaign.ProjectId != scope.ProjectId)
            throw new NotFoundException("Campaign was not found within this project.");

        var baseline = await RequireProjectBaselineAsync(scope, draft.BaselineId, ct);
        if (campaign.BaselineId != baseline.Id.Value)
            throw new ConflictException(
                "Work package baseline must match the campaign baseline. Create the package under the campaign's locked plan version.");
        // Older work may be let go on. New work starts on the current version.
        await RequireCurrentPlanAsync(scope, baseline.Id.Value, ct);

        var revisions = draft.ImplementsRevisionIds ?? Array.Empty<Guid>();
        var workItems = draft.WorkItemIds ?? Array.Empty<Guid>();
        var topics = draft.SpecTopics ?? Array.Empty<string>();

        // A package may only implement content that is part of the plan version it runs under.
        var outsidePlan = revisions.Where(r => !baseline.ApprovedRevisionIds.Contains(r)).ToArray();
        if (outsidePlan.Length > 0)
            throw new ConflictException(
                $"These revisions are not part of the locked plan version this package runs under: {string.Join(", ", outsidePlan)}.");
        foreach (var workItemId in workItems)
        {
            if (await _work.GetWorkItemAsync(scope.TenantId, scope.ProjectId!, new WorkItemId(workItemId), ct) is null)
                throw new NotFoundException($"Work item '{workItemId}' was not found within this project.");
        }
        if (topics.Count > 0)
        {
            var catalog = await _specCatalog.BuildAsync(scope.TenantId, scope.ProjectId!, ct);
            var unknown = topics.Where(t => catalog.Find(t.Trim()) is null).ToArray();
            if (unknown.Length > 0)
                throw new NotFoundException($"Unknown specification topics: {string.Join(", ", unknown)}.");
        }

        var predecessors = await RequirePackageDependenciesAsync(scope, campaign, baseline, draft.DependsOn, ct);

        await RequireAllowedTextAsync(draft.Objective, ct);
        var package = WorkPackage.Create(
            scope.TenantId,
            scope.ProjectId!,
            campaign.Id,
            baseline.Id.Value,
            Guid.NewGuid().ToString("N")[..8], // Auto-generated key
            draft.Objective,
            revisions,
            workItems,
            topics,
            draft.ExecutionLocation,
            draft.Provider);

        await _repository.AddWorkPackageAsync(package, ct);
        await _repository.AddWorkPackageDependenciesAsync(
            predecessors.Select(predecessor => WorkPackageDependency.Link(package, predecessor)).ToList(), ct);
        await RecordStepAsync(scope, "work.package.created", "WorkPackage", package.Id.Value, package.Objective, null, ct);
        await _uow.SaveChangesAsync(ct);
        return package.Id.Value;
    }

    private async Task<List<WorkPackage>> RequirePackageDependenciesAsync(
        AuthorizedScope scope,
        ExecutionCampaign campaign,
        PlanBaseline baseline,
        IReadOnlyList<Guid>? dependsOn,
        CancellationToken ct)
    {
        var requested = new List<Guid>();
        var seen = new HashSet<Guid>();
        if (dependsOn is not null)
        {
            foreach (var id in dependsOn)
            {
                if (id == Guid.Empty || !seen.Add(id))
                    continue;
                requested.Add(id);
            }
        }

        var predecessors = new List<WorkPackage>(requested.Count);
        foreach (var id in requested)
        {
            var predecessor = await _repository.GetWorkPackageByIdAsync(scope.TenantId, new WorkPackageId(id), ct);
            if (predecessor is null || predecessor.ProjectId != scope.ProjectId)
                throw new NotFoundException("A package dependency was not found within this project.");
            if (predecessor.CampaignId != campaign.Id || predecessor.BaselineId != baseline.Id.Value)
                throw new ConflictException("A package dependency must be another package on the same campaign baseline.");
            predecessors.Add(predecessor);
        }

        return predecessors;
    }

    public async Task<WorkPackageAssignmentView> AssignAsync(
        AuthorizedScope scope, Guid workPackageId, Guid runtimeId, CancellationToken ct = default)
    {
        if (runtimeId == Guid.Empty)
            throw new ArgumentException("A package assignment requires a runtime.");

        var package = await _repository.GetWorkPackageByIdAsync(scope.TenantId, new WorkPackageId(workPackageId), ct);
        if (package is null || package.ProjectId != scope.ProjectId)
            throw new NotFoundException("Work package was not found within this project.");

        var existing = await _repository.GetAssignmentByPackageAsync(scope.TenantId, package.Id, ct);
        if (existing is not null)
            throw new ConflictException("This work package is already assigned.");

        var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, new RuntimeId(runtimeId), ct);
        if (runtime is null || runtime.ProjectId != scope.ProjectId)
            throw new NotFoundException("Runtime was not found within this project.");

        var campaign = await _repository.GetCampaignByIdAsync(scope.TenantId, package.CampaignId, ct)
            ?? throw new NotFoundException("Campaign was not found within this project.");
        if (campaign.BaselineId != package.BaselineId)
            throw new ConflictException("The work package is not on its campaign baseline.");

        var offer = await _repository.FindAcceptedOfferAsync(scope.TenantId, package.CampaignId, runtime.Id, ct);
        if (offer is null || offer.AvailableUntil < DateTimeOffset.UtcNow)
            throw new ConflictException("The runtime does not have an accepted participation offer for this campaign.");

        var declared = new HashSet<string>(runtime.Capabilities, StringComparer.Ordinal);
        foreach (var required in offer.RequiredCapabilities)
        {
            var capability = required?.Trim();
            if (string.IsNullOrEmpty(capability))
                continue;
            if (!declared.Contains(capability))
                throw new ConflictException($"Runtime is missing the offered capability '{capability}'.");
        }

        var assignment = WorkPackageAssignment.Assign(package, runtime.Id);
        await _repository.AddWorkPackageAssignmentAsync(assignment, ct);
        await _uow.SaveChangesAsync(ct);
        return new WorkPackageAssignmentView(
            assignment.PackageId.Value,
            assignment.RuntimeId.Value,
            assignment.CampaignId.Value,
            assignment.BaselineId,
            assignment.ContextSnapshotId,
            assignment.SnapshotRevisionIds);
    }

    // --- IIntegrationQueue ---

    public async Task<Guid> EnqueueAsync(AuthorizedScope scope, Guid changeSetId, string idempotencyKey, CancellationToken ct = default)
    {
        var existing = await _repository.GetQueueItemByIdempotencyKeyAsync(scope.TenantId, idempotencyKey, ct);
        if (existing is not null && existing.ProjectId != scope.ProjectId)
            throw new ConflictException("This idempotencyKey is already in use. Choose another one.");
        if (existing != null) return existing.Id.Value;

        var changeSet = await _repository.GetChangeSetByIdAsync(scope.TenantId, new ChangeSetId(changeSetId), ct);
        if (changeSet is null || changeSet.ProjectId != scope.ProjectId)
            throw new NotFoundException("Change set was not found within this project.");
        // Rule 7 of docs/control-plane-rules.md. The lease may have ended by now: an agent lets go of finished work.
        if (!await IsPersonAsync(scope, ct) && !await ActorHeldLeaseAsync(scope, changeSet.WorkPackageId, ct))
            throw new UnauthorizedTenantException(
                "Only an agent that held a lease on this work package can ask for its changes to be integrated.");
        await RequireOpenPackageAsync(scope, changeSet.WorkPackageId.Value, "integrated", ct);

        var item = IntegrationQueueItem.Enqueue(
            scope.TenantId,
            scope.ProjectId!,
            new ChangeSetId(changeSetId),
            idempotencyKey);

        await _repository.AddQueueItemAsync(item, ct);
        await RecordStepAsync(scope, "integration.requested", "IntegrationQueueItem", item.Id.Value,
            await NameOfWorkAsync(scope, changeSet, ct), $"Commit {ShortSha(changeSet)}", ct);
        await _uow.SaveChangesAsync(ct);
        return item.Id.Value;
    }

    public async Task<Decision> DecideAsync(AuthorizedScope scope, Guid queueItemId, long expectedFence, CancellationToken ct = default)
    {
        var item = await _repository.GetQueueItemByIdAsync(scope.TenantId, new IntegrationQueueItemId(queueItemId), ct)
            ?? throw new NotFoundException("Queue item not found.");

        if (item.ProjectId != scope.ProjectId)
            throw new NotFoundException("Queue item not found.");

        // The plan may have changed since this was queued: integrate only work that is still valid now.
        var refusal = await DescribeIntegrationRefusalAsync(scope, item, ct);
        if (refusal is null)
            item.Decide(true, "Accepted: the work package is still part of the current plan.", expectedFence);
        else
            item.Decide(false, refusal, expectedFence);
        return await SaveIntegrationStepAsync(scope, item, "integration.decided", ct);
    }

    public async Task<Decision> RejectAsync(AuthorizedScope scope, Guid queueItemId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Say why it is rejected.");
        var item = await RequireQueueItemAsync(scope, queueItemId, ct);
        await RequireAllowedTextAsync(reason, ct);
        item.Decide(false, $"Rejected: {reason.Trim()}", item.Fence ?? 0);
        return await SaveIntegrationStepAsync(scope, item, "integration.rejected", ct);
    }

    private async Task<IntegrationQueueItem> RequireQueueItemAsync(AuthorizedScope scope, Guid queueItemId, CancellationToken ct)
    {
        var item = await _repository.GetQueueItemByIdAsync(scope.TenantId, new IntegrationQueueItemId(queueItemId), ct);
        if (item is null || item.ProjectId != scope.ProjectId)
            throw new NotFoundException("Queue item not found.");
        return item;
    }

    /// <summary>
    /// Rule 14 of docs/control-plane-rules.md: every step that changes something keeps who did it, what it was about and why.
    /// The record is saved together with the step, so that neither exists without the other.
    /// </summary>
    private Task RecordStepAsync(AuthorizedScope scope, string action, string resourceType, Guid resourceId, string? subject, string? reason, CancellationToken ct) =>
        _audit.AddAsync(AuditRecord.Record(scope.TenantId, scope.ActorId, action, resourceType, resourceId.ToString(),
            JsonSerializer.Serialize(new { projectId = scope.ProjectId!.Value, subject, reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim() }),
            scope.CorrelationId), ct);

    private async Task<string?> NameOfWorkAsync(AuthorizedScope scope, ChangeSet changeSet, CancellationToken ct) =>
        (await _repository.GetWorkPackageByIdAsync(scope.TenantId, changeSet.WorkPackageId, ct))?.Objective;

    private static string ShortSha(ChangeSet changeSet) => changeSet.CommitSha.Length > 7 ? changeSet.CommitSha[..7] : changeSet.CommitSha;

    /// <summary>What people and agents write passes the same content policy as every other text that comes in: no secrets, no source code.</summary>
    private async Task RequireAllowedTextAsync(string text, CancellationToken ct)
    {
        var inspection = await _inspector.InspectAsync(string.Empty, "text/plain", System.Text.Encoding.UTF8.GetBytes(text), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ArgumentException($"The content policy does not allow this text. {string.Join(" ", inspection.Reasons)}");
    }

    /// <summary>The item keeps only the note of its last step. The audit log keeps every one, with who recorded it.</summary>
    private async Task<Decision> SaveIntegrationStepAsync(AuthorizedScope scope, IntegrationQueueItem item, string action, CancellationToken ct)
    {
        var changeSet = await _repository.GetChangeSetByIdAsync(scope.TenantId, item.ChangeSetId, ct);
        await _audit.AddAsync(AuditRecord.Record(scope.TenantId, scope.ActorId, action, "IntegrationQueueItem", item.Id.Value.ToString(),
            JsonSerializer.Serialize(new
            {
                projectId = scope.ProjectId!.Value,
                subject = changeSet is null ? null : await NameOfWorkAsync(scope, changeSet, ct),
                status = item.Status.ToString(),
                outcome = item.Outcome,
            })), ct);
        await _uow.SaveChangesAsync(ct);
        return new Decision(item.Status.ToString(), item.Outcome!, "1.0");
    }

    // --- IKillSwitchAuthority ---

    public async Task ActivateAsync(AuthorizedScope scope, KillSwitchTargetType type, Guid targetId, string reason, DateTimeOffset? expiresAt = null, CancellationToken ct = default)
    {
        var killSwitch = CoordinationKillSwitch.Activate(
            scope.TenantId,
            scope.ProjectId,
            type,
            targetId,
            reason,
            scope.ActorId,
            expiresAt);

        await _repository.AddKillSwitchAsync(killSwitch, ct);
        if (type == KillSwitchTargetType.Runtime)
        {
            foreach (var lease in await _repository.ListActiveLeasesByRuntimeAsync(
                         scope.TenantId, new RuntimeId(targetId), ct))
                lease.Expire();
        }

        await _uow.SaveChangesAsync(ct);
    }

    public async Task<Decision> RecordStageAsync(
        AuthorizedScope scope, Guid queueItemId, string stage, string note, CancellationToken ct = default)
    {
        if (!Enum.TryParse<IntegrationStatus>(stage, ignoreCase: true, out var parsed))
            throw new ArgumentException($"Unknown integration stage '{stage}'.");

        var item = await RequireQueueItemAsync(scope, queueItemId, ct);
        await RequireAllowedTextAsync(note ?? string.Empty, ct);
        item.RecordStage(parsed, note!);
        return await SaveIntegrationStepAsync(scope, item, "integration.stage_recorded", ct);
    }

    public async Task DeactivateAsync(AuthorizedScope scope, Guid killSwitchId, CancellationToken ct = default)
    {
        var killSwitch = await _repository.GetKillSwitchAsync(scope.TenantId, killSwitchId, ct);
        if (killSwitch is null || killSwitch.ProjectId != scope.ProjectId)
            throw new NotFoundException("Nothing is stopped under this id in this project.");
        killSwitch.Deactivate();
        await _uow.SaveChangesAsync(ct);
    }

    public async Task<bool> IsKilledAsync(AuthorizedScope scope, KillSwitchTargetType type, Guid targetId, CancellationToken ct = default)
    {
        return await _repository.IsTargetKilledAsync(scope.TenantId, scope.ProjectId, type, targetId, ct);
    }

    // --- IWorkStatusReader ---

    public async Task<PlanStatusView> GetPlanStatusAsync(AuthorizedScope scope, CancellationToken ct = default)
    {
        var baselines = await _repository.ListBaselinesByProjectAsync(scope.TenantId, scope.ProjectId!, ct);
        var current = baselines.FirstOrDefault();
        var versions = baselines.ToDictionary(b => b.Id.Value);
        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, scope.ProjectId!, ct);
        var work = await _repository.ListWorkPackagesByProjectAsync(scope.TenantId, scope.ProjectId!, ct);
        var campaigns = await _repository.ListCampaignsByProjectAsync(scope.TenantId, scope.ProjectId!, ct);
        var drift = current is null
            ? Array.Empty<ApprovedRevisionDrift>()
            : await ApprovedDriftAsync(scope.TenantId, scope.ProjectId!, current, ct);
        return new PlanStatusView(
            current?.ExpectedPlanVersion ?? 0,
            current?.Id.Value,
            current?.CreatedAt,
            campaigns.Select(c => new CampaignStatusView(
                c.Id.Value,
                c.BaselineId,
                versions.GetValueOrDefault(c.BaselineId)?.ExpectedPlanVersion ?? 0,
                current is not null && plan.Holds(c, work),
                c.Status.ToString(),
                c.Objective,
                versions.GetValueOrDefault(c.BaselineId)?.Label)).ToArray(),
            drift,
            current?.Label);
    }

    public async Task<IReadOnlyList<WorkPackageStatusView>> ListWorkPackagesAsync(AuthorizedScope scope, Guid campaignId,
        CancellationToken ct = default)
    {
        var campaign = await _repository.GetCampaignByIdAsync(scope.TenantId, new CampaignId(campaignId), ct);
        if (campaign is null || campaign.ProjectId != scope.ProjectId)
            throw new NotFoundException("Campaign was not found within this project.");
        var packages = await _repository.ListWorkPackagesByCampaignAsync(scope.TenantId, campaign.Id, ct);
        var views = new List<WorkPackageStatusView>();
        foreach (var package in packages)
            views.Add(await DescribeWorkAsync(scope, package, ct));
        return views;
    }

    public async Task<WorkPackageStatusView> GetWorkStatusAsync(AuthorizedScope scope, Guid workPackageId,
        CancellationToken ct = default)
    {
        var package = await _repository.GetWorkPackageByIdAsync(scope.TenantId, new WorkPackageId(workPackageId), ct);
        if (package is null || package.ProjectId != scope.ProjectId)
            throw new NotFoundException("Work package was not found within this project.");
        return await DescribeWorkAsync(scope, package, ct);
    }

    public async Task<WorkthroughView> ReportWorkthroughAsync(
        AuthorizedScope scope,
        Guid workPackageId,
        string kind,
        string outcome,
        string? whatSucceeded = null,
        string? blockedReason = null,
        Guid? changeSetId = null,
        IReadOnlyList<string>? steps = null,
        CancellationToken ct = default)
    {
        var package = await _repository.GetWorkPackageByIdAsync(scope.TenantId, new WorkPackageId(workPackageId), ct);
        if (package is null || package.ProjectId != scope.ProjectId)
            throw new NotFoundException("Work package was not found within this project.");

        if (!Enum.TryParse<WorkthroughKind>(kind, ignoreCase: true, out var parsedKind))
            throw new ArgumentException("kind must be Succeeded or Blocked.", nameof(kind));

        // Identity is checked before the plan gate. An agent that never held a lease is forbidden even
        // when the plan has also moved; a plan-change conflict is only for an agent that did the work.
        // The lease may have expired, been released, or been stopped by a plan change: a final claim is
        // still allowed, but one agent cannot overwrite what another reports about work it never touched.
        if (!await ActorHeldLeaseAsync(scope, package.Id, ct))
            throw new UnauthorizedTenantException(
                "Only an agent that held a lease on this work package can report a workthrough for it.");

        // A success report is a progress transition and must pass the same eligibility gate as leases
        // and integration. A blocked/rejected-attempt report may still be recorded without moving Work.
        if (parsedKind == WorkthroughKind.Succeeded)
            await RequireOpenPackageAsync(scope, workPackageId, "reported", ct);

        // The same content policy as every other free-text ingress: no secrets and no source code.
        var text = string.Join("\n", new[] { outcome, whatSucceeded, blockedReason }
            .Concat(steps ?? Array.Empty<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t)));
        var inspection = await _inspector.InspectAsync(
            string.Empty, "text/plain", System.Text.Encoding.UTF8.GetBytes(text), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException(
                "The workthrough was rejected by the content policy. Describe what happened; do not paste source code or secrets.",
                inspection.Reasons);

        if (changeSetId is { } csId)
        {
            var changeSet = await _repository.GetChangeSetByIdAsync(scope.TenantId, new ChangeSetId(csId), ct);
            if (changeSet is null || changeSet.ProjectId != scope.ProjectId || changeSet.WorkPackageId != package.Id)
                throw new NotFoundException("Change set was not found for this work package.");
        }

        var workthrough = WorkPackageWorkthrough.Record(
            scope.TenantId,
            scope.ProjectId!,
            package.Id,
            scope.ActorId,
            parsedKind,
            outcome,
            whatSucceeded,
            blockedReason,
            steps,
            changeSetId);

        await _repository.AddWorkthroughAsync(workthrough, ct);
        await _audit.AddAsync(
            AuditRecord.Record(
                scope.TenantId,
                scope.ActorId,
                "work.package.workthrough_recorded",
                "WorkPackageWorkthrough",
                workthrough.Id.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = scope.ProjectId!.Value,
                    workPackageId = package.Id.Value,
                    subject = package.Objective,
                    kind = workthrough.Kind.ToString(),
                    outcome = workthrough.Outcome,
                    blockedReason = workthrough.BlockedReason,
                    changeSetId = workthrough.ChangeSetId,
                    stepCount = workthrough.Steps.Count,
                }),
                scope.CorrelationId),
            ct);
        await _uow.SaveChangesAsync(ct);

        return MapWorkthrough(workthrough);
    }

    private async Task<WorkPackageStatusView> DescribeWorkAsync(AuthorizedScope scope, WorkPackage package, CancellationToken ct)
    {
        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, scope.ProjectId!, ct);
        var version = await _repository.GetBaselineByIdAsync(scope.TenantId, new BaselineId(package.BaselineId), ct);
        var blocked = await DescribeBlockedPackageAsync(scope, package, ct);
        var latest = await _repository.GetLatestWorkthroughAsync(scope.TenantId, package.Id, ct);
        var dependencies = await _repository.ListDependenciesByPackageAsync(scope.TenantId, package.Id, ct);
        var assignment = await _repository.GetAssignmentByPackageAsync(scope.TenantId, package.Id, ct);
        var decision = await _rebaseDecisions.GetLatestForWorkPackageAsync(scope.TenantId, package.Id, ct);
        var drift = await PackageDriftAsync(scope, package, ct);
        return new WorkPackageStatusView(
            package.Id.Value,
            package.CampaignId.Value,
            package.BaselineId,
            version?.ExpectedPlanVersion ?? 0,
            plan.Current is not null && plan.Holds(package),
            package.Key,
            package.Objective,
            package.Status.ToString(),
            blocked is null,
            blocked,
            package.ScopeRevisionIds,
            package.ScopeWorkItemIds,
            package.ScopeSpecTopics,
            package.IsUnscoped,
            latest is null ? null : MapWorkthrough(latest),
            package.ExecutionLocation.ToString(),
            package.Provider,
            dependencies.Select(dependency => dependency.DependsOnPackageId.Value).ToArray(),
            assignment?.RuntimeId.Value,
            assignment?.ContextSnapshotId,
            assignment?.SnapshotRevisionIds,
            decision?.ContinuationWorkPackageId?.Value,
            drift,
            await DescribeIntegrationsAsync(scope, package.Id, ct),
            (await _sourceControl.ListFindingsAsync(scope.TenantId, scope.ProjectId!, package.Id, NewestFindings, ct))
                .Select(finding => new WorkFindingView(finding.Control.ToString(), finding.Outcome.ToString(), finding.Says, finding.Branch, finding.CommitSha, finding.SeenAt))
                .ToArray(),
            version?.Label,
            plan.NoteFor(package));
    }

    private const int NewestFindings = 10;

    /// <summary>The newest first. Older ones only tell what was put right since.</summary>
    private async Task<IReadOnlyList<WorkIntegrationView>> DescribeIntegrationsAsync(AuthorizedScope scope, WorkPackageId packageId, CancellationToken ct)
    {
        const int newest = 10;
        var items = await _repository.ListQueueItemsByPackageAsync(scope.TenantId, scope.ProjectId!, packageId, newest, ct);
        var changeSets = (await _repository.ListChangeSetsByIdsAsync(scope.TenantId, scope.ProjectId!,
            items.Select(item => item.ChangeSetId).Distinct().ToArray(), ct)).ToDictionary(changeSet => changeSet.Id);
        return items.Select(item => new WorkIntegrationView(item.Id.Value, item.ChangeSetId.Value,
            changeSets.GetValueOrDefault(item.ChangeSetId)?.CommitSha, item.Status.ToString(), item.Outcome, item.CreatedAt, item.DecidedAt)).ToArray();
    }

    private async Task<bool> IsPersonAsync(AuthorizedScope scope, CancellationToken ct) =>
        (await _principals.GetByIdAsync(scope.TenantId, scope.ActorId, ct))?.Type == PrincipalType.Human;

    private async Task<bool> ActorHeldLeaseAsync(AuthorizedScope scope, WorkPackageId packageId, CancellationToken ct, bool stillHolds = false)
    {
        foreach (var lease in await _repository.ListLeasesByWorkPackageAsync(scope.TenantId, packageId, ct))
        {
            if (stillHolds && (lease.Status != LeaseStatus.Active || lease.ExpiresAt <= DateTimeOffset.UtcNow))
                continue;
            var runtime = await _repository.GetRuntimeByIdAsync(scope.TenantId, lease.RuntimeId, ct);
            if (runtime is not null && runtime.PrincipalId == scope.ActorId)
                return true;
        }

        return false;
    }

    private static WorkthroughView MapWorkthrough(WorkPackageWorkthrough w) => new(
        w.Id.Value,
        w.WorkPackageId.Value,
        w.RecordedBy.Value,
        w.Kind.ToString(),
        w.Outcome,
        w.WhatSucceeded,
        w.BlockedReason,
        w.Steps,
        w.ChangeSetId,
        w.RecordedAt);

    // --- Plan-change enforcement ---

    /// <summary>
    /// The single gate every execution step passes through. Work can progress only while its package is
    /// open, its campaign has not been suspended, completed or failed (for example because a newer plan
    /// version was locked), and no kill switch stops the campaign.
    /// </summary>
    private async Task<WorkPackage> RequireOpenPackageAsync(
        AuthorizedScope scope, Guid workPackageId, string action, CancellationToken ct)
    {
        var package = await _repository.GetWorkPackageByIdAsync(scope.TenantId, new WorkPackageId(workPackageId), ct);
        if (package is null || package.ProjectId != scope.ProjectId)
            throw new NotFoundException("Work package was not found within this project.");

        var problem = await DescribeBlockedPackageAsync(scope, package, ct);
        if (problem is not null)
            throw new ConflictException($"This work cannot be {action}: {problem}");
        return package;
    }

    private async Task<string?> DescribeBlockedPackageAsync(AuthorizedScope scope, WorkPackage package, CancellationToken ct)
    {
        if (!package.IsOpen)
        {
            var continued = await _rebaseDecisions.GetLatestForWorkPackageAsync(scope.TenantId, package.Id, ct);
            if (continued is { RequiresContextRefresh: true, ContinuationWorkPackageId: { } changed })
                return $"it goes on as work package {changed.Value:D}. {continued.Reason} " + ReadItAgain;
            if (continued?.ContinuationWorkPackageId is { } next)
            {
                return "the work package is " + package.Status +
                    ". The same revisions continue on work package " + next.Value.ToString("D") +
                    ". Take a new lease there; do not redesign them.";
            }

            return $"the work package is {package.Status}.";
        }

        var campaign = await _repository.GetCampaignByIdAsync(scope.TenantId, package.CampaignId, ct);
        if (campaign is null)
            return "its campaign no longer exists.";
        if (campaign.Status == CampaignStatus.Suspended)
            return "its campaign is suspended, usually because a newer plan version was locked. Check the plan change before continuing.";
        if (campaign.Status is CampaignStatus.Completed or CampaignStatus.Failed)
            return $"its campaign is {campaign.Status}.";
        if (await _repository.IsTargetKilledAsync(scope.TenantId, campaign.ProjectId, KillSwitchTargetType.Campaign, campaign.Id.Value, ct))
            return "its campaign has been stopped by a kill switch.";
        var plan = await _versionChange.ReadPlanAsync(scope.TenantId, package.ProjectId, ct);
        if (!plan.Holds(package))
            return $"plan version {plan.Current!.Label} stopped it. An Owner or Admin decides on Plan versions what happens to it.";

        var unresolved = await _semanticConflicts.ListUnresolvedByProjectAsync(
            scope.TenantId, package.ProjectId, ct);
        if (unresolved.Any(conflict =>
                package.ScopeRevisionIds.Count == 0
                || package.ScopeRevisionIds.Any(revisionId =>
                    conflict.InvolvesRevision(new KnowledgeRevisionId(revisionId)))))
        {
            return "an unresolved semantic conflict blocks dependent execution.";
        }

        var latestContext = await _contexts.GetLatestForTaskAsync(
            scope.TenantId, package.ProjectId, package.Key, ct);
        if (latestContext is { IsStale: true })
            return "its context package is stale. Assemble a new context after an approved rebase/replan.";

        if (await WaitsForReadingAsync(scope, package, ct) is { ReadAgainAt: null } waits)
        {
            var context = await _contexts.GetLatestCurrentForTaskAsync(
                scope.TenantId, package.ProjectId, package.Key, ct);
            if (context is null || context.CreatedAt < waits.AuthorizedAt)
                return $"its design was not read again since the plan changed. {waits.Reason} " + ReadItAgain;
        }

        return null;
    }

    private const string ReadItAgain = "Read the design with get_implementation_bundle, then say with confirm_design_read on that work package what the change means for it.";

    /// <summary>The newest decision that lets this work go on only after its design was read again. Null when there is none.</summary>
    private async Task<PlanRebaseDecision?> WaitsForReadingAsync(AuthorizedScope scope, WorkPackage package, CancellationToken ct)
    {
        var decisions = (await _rebaseDecisions.ListForWorkPackageAsync(scope.TenantId, package.Id, ct)).ToList();
        if (package.PredecessorWorkPackageId is { } predecessor)
            decisions.AddRange((await _rebaseDecisions.ListForWorkPackageAsync(scope.TenantId, predecessor, ct)).Where(decision => decision.ContinuationWorkPackageId == package.Id));
        return decisions.Where(decision => decision.RequiresContextRefresh).MaxBy(decision => decision.AuthorizedAt);
    }

    public async Task<WorkPackageStatusView> ConfirmDesignReadAsync(AuthorizedScope scope, Guid workPackageId, string note, CancellationToken ct = default)
    {
        var package = await _repository.GetWorkPackageByIdAsync(scope.TenantId, new WorkPackageId(workPackageId), ct);
        if (package is null || package.ProjectId != scope.ProjectId)
            throw new NotFoundException("Work package was not found within this project.");
        if (!package.IsOpen || await WaitsForReadingAsync(scope, package, ct) is not { } waits)
            throw new ConflictException("This work does not wait for its design to be read again. get_work_status says what it waits for.");
        await RequireAllowedTextAsync(note, ct);

        if (waits.ReadAgainAt is null)
        {
            waits.ConfirmReadAgain(scope.ActorId, note);
            await RecordStepAsync(scope, "work.design.read_again", "WorkPackage", package.Id.Value, package.Objective, waits.ReadAgainNote, ct);
            await _uow.SaveChangesAsync(ct);
        }

        return await DescribeWorkAsync(scope, package, ct);
    }

    private async Task<string?> DescribeIntegrationRefusalAsync(AuthorizedScope scope, IntegrationQueueItem item, CancellationToken ct)
    {
        var changeSet = await _repository.GetChangeSetByIdAsync(scope.TenantId, item.ChangeSetId, ct);
        if (changeSet is null)
            return "Rejected: the change set no longer exists.";
        var package = await _repository.GetWorkPackageByIdAsync(scope.TenantId, changeSet.WorkPackageId, ct);
        if (package is null)
            return "Rejected: the work package no longer exists.";
        var problem = await DescribeBlockedPackageAsync(scope, package, ct);
        return problem is null ? null : $"Rejected: {problem}";
    }

    // --- Mappings ---

    private static MessageView Map(CoordinationMessage m) => new(
        m.Id.Value,
        m.ChannelId.Value,
        m.Sequence,
        m.SenderId.Value,
        m.RuntimeId.Value,
        m.MessageType,
        m.SchemaVersion,
        m.PayloadJson,
        m.CreatedAt);

    private static LeaseView Map(TaskLease l) => new(
        l.Id.Value,
        l.WorkPackageId.Value,
        l.RuntimeId.Value,
        l.ResourceScope,
        l.Fence,
        l.ExpiresAt,
        l.Status.ToString(),
        l.Branch);
}
