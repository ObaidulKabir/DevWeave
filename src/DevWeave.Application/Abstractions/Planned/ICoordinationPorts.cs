using DevWeave.Domain.Identity;
using DevWeave.Application.Planning;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Coordination;

namespace DevWeave.Application.Abstractions.Planned;

// Coordination ports are proposal-only (MCO-001..048, MCP-001..036). No method authorizes
// itself: implementations must recheck the authenticated scope, baseline, grant and fence.
public interface IPlanBaselines
{
    Task<BaselineLockPreview> PreviewLockAsync(AuthorizedScope scope, CancellationToken ct = default);
    Task<Guid> LockAsync(AuthorizedScope scope, BaselineDraft draft, CancellationToken ct = default);
    Task<ExportManifest> DescribeAsync(AuthorizedScope scope, Guid baselineId,
        CancellationToken ct = default);
    Task<IReadOnlyList<BaselineSummary>> ListBaselinesAsync(AuthorizedScope scope, CancellationToken ct = default);
    Task<int> SuspendDriftedCampaignsAsync(AuthorizedScope scope, CancellationToken ct = default);
}

/// <summary>Server-computed lock preview including plan version CAS and drift vs the last baseline.</summary>
public sealed record BaselineLockPreview(
    bool CanLock,
    IReadOnlyList<PlanLockItem> Items,
    IReadOnlyList<PlanLockBlocker> Blockers,
    int CurrentPlanVersion,
    int NextPlanVersion,
    PlanDriftReport Drift,
    string? CurrentVersion = null,
    PlanVersionAdvice? Advice = null);

/// <summary>Which kind of version fits the change and why, with what each kind would do. Null while the plan cannot be locked.</summary>
public sealed record PlanVersionAdvice(string Suggested, string Why, IReadOnlyList<PlanVersionChoice> Choices);

public sealed record PlanVersionChoice(string Kind, string Version, IReadOnlyList<WorkEffectView> Effects);

/// <summary>What a new version does to one piece of work: GoesOn, GoesOnAndChecks, ReadsAgain or Stops.</summary>
public sealed record WorkEffectView(Guid WorkPackageId, string Objective, string Effect, string Why);

public sealed record PlanDriftReport(
    bool HasDrift,
    Guid? LastBaselineId,
    int? LastPlanVersion,
    IReadOnlyList<string> AddedKeys,
    IReadOnlyList<string> RemovedKeys,
    IReadOnlyList<string> ChangedKeys,
    IReadOnlyList<string> StaleWorkLinkKeys,
    IReadOnlyList<Guid> ActiveCampaignIdsOnPriorBaselines);

public sealed record BaselineSummary(
    Guid Id,
    string Goal,
    int PlanVersion,
    int RevisionCount,
    DateTimeOffset CreatedAt,
    string Version);

public interface ICodebaseRegistry
{
    Task<Guid> RegisterAsync(AuthorizedScope scope, string provider, string repositoryId,
        string targetBranch, string baseCommitSha, CancellationToken ct = default);
    /// <summary>
    /// Registers a pointer unless an Owner or Admin retired the very same one. That one stays retired, and the answer is null.
    /// When an agent proposed it, the project's rule for pointers of agents holds, also when a person approved the plan it was in.
    /// </summary>
    Task<Guid?> RegisterUnlessRetiredAsync(AuthorizedScope scope, PrincipalId proposedBy, string provider, string repositoryId,
        string targetBranch, string baseCommitSha, CancellationToken ct = default);
    /// <summary>The pointers a campaign can start from, the primary one of each repository first.</summary>
    Task<IReadOnlyList<CodebaseTargetView>> ListAsync(AuthorizedScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<CodebaseTargetView>> ListWithRetiredAsync(AuthorizedScope scope, CancellationToken ct = default);
    Task<Guid> RecordChangeSetAsync(AuthorizedScope scope, ChangeSetDraft draft,
        CancellationToken ct = default);
}

public interface ICampaignCoordinator
{
    Task<Guid> CreateAsync(AuthorizedScope scope, CampaignDraft draft, CancellationToken ct = default);
    Task<Decision> TransitionAsync(AuthorizedScope scope, Guid campaignId,
        TransitionCommand command, CancellationToken ct = default);
}

public interface IRuntimeRegistry
{
    Task<Guid> RegisterAsync(AuthorizedScope scope, RuntimeRegistration registration,
        CancellationToken ct = default);
    Task HeartbeatAsync(AuthorizedScope scope, Guid runtimeId, DateTimeOffset observedAt,
        CancellationToken ct = default);
    Task RevokeAsync(AuthorizedScope scope, Guid runtimeId, CancellationToken ct = default);
    /// <summary>The runtime made a call, so its agent is there.</summary>
    Task SeenAsync(AuthorizedScope scope, Guid runtimeId, CancellationToken ct = default);
}

public interface IParticipationScheduler
{
    Task<Guid> OfferAsync(AuthorizedScope scope, OfferDraft offer, CancellationToken ct = default);
    Task<Decision> DecideAsync(AuthorizedScope scope, Guid offerId, bool accept,
        CancellationToken ct = default);
    Task<Guid> CreatePackageAsync(AuthorizedScope scope, PackageDraft draft,
        CancellationToken ct = default);
    Task<WorkPackageAssignmentView> AssignAsync(AuthorizedScope scope, Guid workPackageId, Guid runtimeId,
        CancellationToken ct = default);
}

public interface ILeaseAuthority
{
    Task<LeaseView> AcquireAsync(AuthorizedScope scope, LeaseRequest request,
        CancellationToken ct = default);
    Task<LeaseView> RenewAsync(AuthorizedScope scope, Guid leaseId, long expectedFence,
        DateTimeOffset expiresAt, Guid runtimeId, CancellationToken ct = default);
    Task ReleaseAsync(AuthorizedScope scope, Guid leaseId, long expectedFence, Guid runtimeId,
        CancellationToken ct = default);
}

public interface IExternalWorkspaceProvider
{
    // Only external identity and metadata are returned; source content never crosses this port.
    Task<string> PrepareReferenceAsync(AuthorizedScope scope, Guid workPackageId,
        string baseCommitSha, CancellationToken ct = default);
}

public interface IIntegrationQueue
{
    Task<Guid> EnqueueAsync(AuthorizedScope scope, Guid changeSetId, string idempotencyKey,
        CancellationToken ct = default);
    Task<Decision> DecideAsync(AuthorizedScope scope, Guid queueItemId, long expectedFence,
        CancellationToken ct = default);
    /// <summary>A person says no, and why. <see cref="DecideAsync"/> only asks whether the work is still on the current plan.</summary>
    Task<Decision> RejectAsync(AuthorizedScope scope, Guid queueItemId, string reason, CancellationToken ct = default);
    Task<Decision> RecordStageAsync(AuthorizedScope scope, Guid queueItemId, string stage, string note,
        CancellationToken ct = default);
}

public interface IProjectMcpDirectory
{
    Task<string> GetServiceRefAsync(AuthorizedScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<string>> DiscoverCapabilitiesAsync(AuthorizedScope scope,
        CancellationToken ct = default);
}

public interface IKillSwitchAuthority
{
    Task ActivateAsync(AuthorizedScope scope, KillSwitchTargetType type, Guid targetId,
        string reason, DateTimeOffset? expiresAt = null, CancellationToken ct = default);
    Task DeactivateAsync(AuthorizedScope scope, Guid killSwitchId, CancellationToken ct = default);
    Task<bool> IsKilledAsync(AuthorizedScope scope, KillSwitchTargetType type, Guid targetId,
        CancellationToken ct = default);
}

public interface ICoordinationChannels
{
    Task<Guid> OpenAsync(AuthorizedScope scope, string channelType, Guid? campaignId,
        Guid? workPackageId, CancellationToken ct = default);
    Task<MessageView> SendAsync(AuthorizedScope scope, Guid runtimeId, MessageDraft message,
        CancellationToken ct = default);
    Task<Page<MessageView>> ReplayAsync(AuthorizedScope scope, Guid channelId, long afterSequence,
        int limit, CancellationToken ct = default);
    Task AcknowledgeAsync(AuthorizedScope scope, Guid channelId, long processedThroughSequence,
        CancellationToken ct = default);
    Task NotifyAsync(AuthorizedScope scope, Guid channelId, long throughSequence,
        CancellationToken ct = default);
    Task AcceptAsync(AuthorizedScope scope, Guid channelId, long throughSequence,
        CancellationToken ct = default);
    Task<MessageDeliveryView> DeliveryAsync(AuthorizedScope scope, Guid channelId, long throughSequence,
        CancellationToken ct = default);
}

public interface IAgentHandoffs
{
    Task<Guid> ProposeAsync(AuthorizedScope scope, HandoffDraft draft, CancellationToken ct = default);
    Task<Decision> DecideAsync(AuthorizedScope scope, Guid handoffId, bool accept,
        CancellationToken ct = default);
}

public interface ICoordinationEvents
{
    Task<Page<CoordinationEventView>> ReplayAsync(AuthorizedScope scope, Guid campaignId,
        long afterSequence, int limit, CancellationToken ct = default);
}

/// <summary>
/// Read-only execution status for agents and Studio: which plan version is current, and whether a given
/// piece of work may still progress (and if not, why). Agents call this after any refusal or plan notice.
/// </summary>
public interface IWorkStatusReader
{
    Task<PlanStatusView> GetPlanStatusAsync(AuthorizedScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<WorkPackageStatusView>> ListWorkPackagesAsync(AuthorizedScope scope, Guid campaignId,
        CancellationToken ct = default);
    Task<WorkPackageStatusView> GetWorkStatusAsync(AuthorizedScope scope, Guid workPackageId,
        CancellationToken ct = default);
    /// <summary>The agent read the changed design and says what it means for the work. The work can then go on.</summary>
    Task<WorkPackageStatusView> ConfirmDesignReadAsync(AuthorizedScope scope, Guid workPackageId, string note,
        CancellationToken ct = default);
    /// <summary>
    /// Agent writes a workthrough: success (outcome + whatSucceeded) or blockage (outcome + blockedReason).
    /// Append-only claim; never verification or approval. Allowed even when canProgress is false.
    /// </summary>
    Task<WorkthroughView> ReportWorkthroughAsync(
        AuthorizedScope scope,
        Guid workPackageId,
        string kind,
        string outcome,
        string? whatSucceeded = null,
        string? blockedReason = null,
        Guid? changeSetId = null,
        IReadOnlyList<string>? steps = null,
        CancellationToken ct = default);
}

public sealed record ApprovedRevisionDrift(
    Guid ItemId,
    string Key,
    Guid LockedRevisionId,
    Guid ApprovedRevisionId);

public sealed record PlanStatusView(
    int CurrentPlanVersion,
    Guid? CurrentBaselineId,
    DateTimeOffset? LockedAt,
    IReadOnlyList<CampaignStatusView> Campaigns,
    IReadOnlyList<ApprovedRevisionDrift>? ApprovedRevisionDrift = null,
    string? CurrentVersion = null);

public sealed record CampaignStatusView(
    Guid Id,
    Guid BaselineId,
    int PlanVersion,
    bool OnCurrentPlan,
    string Status,
    string Objective,
    string? Version = null);

public sealed record WorkPackageAssignmentView(
    Guid WorkPackageId,
    Guid RuntimeId,
    Guid CampaignId,
    Guid BaselineId,
    Guid ContextSnapshotId,
    IReadOnlyList<Guid> SnapshotRevisionIds);

public sealed record WorkPackageStatusView(
    Guid Id,
    Guid CampaignId,
    Guid BaselineId,
    int PlanVersion,
    bool OnCurrentPlan,
    string Key,
    string Objective,
    string Status,
    bool CanProgress,
    string? BlockedReason,
    IReadOnlyList<Guid> ImplementsRevisionIds,
    IReadOnlyList<Guid> WorkItemIds,
    IReadOnlyList<string> SpecTopics,
    bool Unscoped,
    WorkthroughView? LatestWorkthrough = null,
    string ExecutionLocation = "CustomerManaged",
    string Provider = "customer",
    IReadOnlyList<Guid>? DependsOnPackageIds = null,
    Guid? AssignedRuntimeId = null,
    Guid? ContextSnapshotId = null,
    IReadOnlyList<Guid>? SnapshotRevisionIds = null,
    Guid? ContinuationWorkPackageId = null,
    IReadOnlyList<ApprovedRevisionDrift>? RevisionDrift = null,
    IReadOnlyList<WorkIntegrationView>? Integrations = null,
    IReadOnlyList<WorkFindingView>? Findings = null,
    string? Version = null,
    string? PlanNote = null);

/// <summary>What DevWeave noticed about a push for the package while one of the project's rules was on. Advice, not a refusal.</summary>
public sealed record WorkFindingView(
    string Control,
    string Outcome,
    string Says,
    string Branch,
    string CommitSha,
    DateTimeOffset SeenAt);

/// <summary>
/// What became of an integration that was asked for with one of the package's change sets. Outcome is the note of its last step:
/// for a rejected one, the reason. Read-only for agents; a decision stays with people.
/// </summary>
public sealed record WorkIntegrationView(
    Guid QueueItemId,
    Guid ChangeSetId,
    string? CommitSha,
    string Status,
    string? Outcome,
    DateTimeOffset RequestedAt,
    DateTimeOffset? DecidedAt);

public sealed record WorkthroughView(
    Guid Id,
    Guid WorkPackageId,
    Guid RecordedBy,
    string Kind,
    string Outcome,
    string WhatSucceeded,
    string? BlockedReason,
    IReadOnlyList<string> Steps,
    Guid? ChangeSetId,
    DateTimeOffset RecordedAt);
