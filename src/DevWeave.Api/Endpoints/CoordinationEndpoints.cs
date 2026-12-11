using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Coordination;
using DevWeave.Application.Planning;
using DevWeave.Application.SourceControl;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using Microsoft.AspNetCore.Mvc;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// REST surface for plan baselines, campaigns, runtimes, leases, channels, codebase targets,
/// change sets and integration queue (SRS MCO / MCP coordination plane).
/// </summary>
public static class CoordinationEndpoints
{
    public static IEndpointRouteBuilder MapCoordinationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Agents need an active grant on this project for every route here, as they do for the matching
        // MCP tools: ExecuteWorkflow unless a route names its own rule.
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}/projects/{projectId:guid}/coordination")
            .RequireAuthorization()
            .RequireAgentProjectGrant(AgentGrantRequirement.Of(AgentCapability.ExecuteWorkflow));

        group.MapGet("/baselines/preview", PreviewBaselineAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/baselines", ListBaselinesAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/baselines", LockBaselineAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/baselines/{baselineId:guid}", DescribeBaselineAsync);
        group.MapPost("/campaigns/suspend-drifted", SuspendDriftedCampaignsAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapPost("/codebase-targets", RegisterCodebaseTargetAsync)
            .RequireAgentGrant(AgentGrantRequirement.SameAsTool("register_codebase_target"));
        group.MapGet("/codebase-targets", ListCodebaseTargetsAsync)
            .RequireAgentGrant(AgentGrantRequirement.SameAsTool("list_codebase_targets"));
        // What an Owner or Admin does with the pointers; RepositoryPointers checks that they are one.
        group.MapPost("/codebase-targets/{targetId:guid}/accept", AcceptCodebaseTargetAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/codebase-targets/{targetId:guid}/retire", RetireCodebaseTargetAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/codebase-targets/{targetId:guid}/restore", RestoreCodebaseTargetAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/codebase-targets/{targetId:guid}/primary", MakeCodebaseTargetPrimaryAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/change-sets", RecordChangeSetAsync);
        group.MapGet("/change-sets", ListChangeSetsAsync);

        group.MapPost("/campaigns", CreateCampaignAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/campaigns", ListCampaignsAsync);
        group.MapPost("/campaigns/{campaignId:guid}/transition", TransitionCampaignAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/campaigns/{campaignId:guid}/packages", ListPackagesAsync);
        group.MapGet("/plan-status", GetPlanStatusAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/packages/{workPackageId:guid}/status", GetWorkStatusAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapPost("/runtimes", RegisterRuntimeAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapGet("/runtimes", ListRuntimesAsync);
        group.MapPost("/runtimes/{runtimeId:guid}/heartbeat", HeartbeatRuntimeAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapPost("/runtimes/{runtimeId:guid}/revoke", RevokeRuntimeAsync);

        // Stopping one agent at once, and letting it work again (rule 11 of docs/control-plane-rules.md). The membership middleware lets
        // only an Owner or Admin change it.
        group.MapGet("/stops", ListStopsAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/stops", StopAgentAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/stops/{stopId:guid}/lift", LetAgentWorkAgainAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapPost("/packages", CreatePackageAsync);
        group.MapPost("/packages/{workPackageId:guid}/assignments", AssignPackageAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/offers", OfferParticipationAsync);
        group.MapPost("/offers/{offerId:guid}/decide", DecideOfferAsync);

        group.MapPost("/leases", AcquireLeaseAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapGet("/leases", ListActiveLeasesAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/leases/{leaseId:guid}/renew", RenewLeaseAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapPost("/leases/{leaseId:guid}/release", ReleaseLeaseAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);

        group.MapPost("/channels", OpenChannelAsync);
        group.MapGet("/channels", ListChannelsAsync);
        group.MapPost("/channels/{channelId:guid}/messages", SendMessageAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapGet("/channels/{channelId:guid}/messages", ReplayMessagesAsync);
        group.MapPost("/channels/{channelId:guid}/ack", AcknowledgeAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapPost("/channels/{channelId:guid}/notify", NotifyChannelAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapPost("/channels/{channelId:guid}/accept", AcceptChannelAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        group.MapGet("/channels/{channelId:guid}/delivery", DeliveryAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);

        group.MapGet("/integration-queue", ListIntegrationQueueAsync);
        group.MapPost("/integration-queue/{queueItemId:guid}/reject", RejectIntegrationAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("/integration-queue", EnqueueIntegrationAsync);
        group.MapPost("/integration-queue/{queueItemId:guid}/stage", RecordIntegrationStageAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        // Only people (or a future integration principal) advance merge state: DEVW-ARCH-001 §5.2, SRS
        // IntegrationQueueItem. Agents may queue an integration but never decide one.
        group.MapPost("/integration-queue/{queueItemId:guid}/decide", DecideIntegrationAsync)
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapGet("/mcp", GetMcpDirectoryAsync);

        group.MapPost("/workspace-refs", PrepareWorkspaceRefAsync);

        return endpoints;
    }

    private static AuthorizedScope Scope(Guid tenantId, Guid projectId, HttpContext http, string purpose) =>
        new(new TenantId(tenantId), AuthenticatedPrincipal.GetId(http), new ProjectId(projectId), purpose, http.TraceIdentifier);

    private static async Task<IResult> PreviewBaselineAsync(
        Guid tenantId, Guid projectId, IPlanBaselines baselines, HttpContext http, CancellationToken ct)
    {
        var preview = await baselines.PreviewLockAsync(Scope(tenantId, projectId, http, "Preview plan baseline"), ct);
        return Results.Ok(new PlanLockPreviewResponse(
            preview.CanLock,
            preview.Items.Select(i => new PlanLockItemResponse(
                i.ItemId.Value, i.Key, i.Title, i.TypeId, i.RevisionId.Value, i.RevisionNumber, i.ParentKey)).ToList(),
            preview.Blockers.Select(b => new PlanLockBlockerResponse(b.Key, b.Reason)).ToList(),
            preview.CurrentPlanVersion,
            preview.NextPlanVersion,
            new PlanDriftResponse(
                preview.Drift.HasDrift,
                preview.Drift.LastBaselineId,
                preview.Drift.LastPlanVersion,
                preview.Drift.AddedKeys,
                preview.Drift.RemovedKeys,
                preview.Drift.ChangedKeys,
                preview.Drift.StaleWorkLinkKeys,
                preview.Drift.ActiveCampaignIdsOnPriorBaselines),
            preview.CurrentVersion,
            preview.Advice));
    }

    private static async Task<IResult> ListBaselinesAsync(
        Guid tenantId, Guid projectId, IPlanBaselines baselines, HttpContext http, CancellationToken ct)
    {
        var list = await baselines.ListBaselinesAsync(Scope(tenantId, projectId, http, "List plan baselines"), ct);
        return Results.Ok(list.Select(b => new
        {
            id = b.Id,
            goal = b.Goal,
            planVersion = b.PlanVersion,
            version = b.Version,
            revisionCount = b.RevisionCount,
            createdAt = b.CreatedAt,
        }));
    }

    private static async Task<IResult> LockBaselineAsync(
        Guid tenantId, Guid projectId, [FromBody] BaselineDraft draft,
        IPlanBaselines baselines, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await baselines.LockAsync(Scope(tenantId, projectId, http, "Lock plan baseline"), draft, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/baselines/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> DescribeBaselineAsync(
        Guid tenantId, Guid projectId, Guid baselineId,
        IPlanBaselines baselines, HttpContext http, CancellationToken ct)
    {
        try
        {
            var manifest = await baselines.DescribeAsync(Scope(tenantId, projectId, http, "Describe baseline"), baselineId, ct);
            return Results.Ok(manifest);
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> SuspendDriftedCampaignsAsync(
        Guid tenantId, Guid projectId, IPlanBaselines baselines, HttpContext http, CancellationToken ct)
    {
        try
        {
            var suspended = await baselines.SuspendDriftedCampaignsAsync(
                Scope(tenantId, projectId, http, "Suspend campaigns on prior plan baselines"), ct);
            return Results.Ok(new { suspended });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> RegisterCodebaseTargetAsync(
        Guid tenantId, Guid projectId, [FromBody] CodebaseTargetDraft draft,
        ICodebaseRegistry registry, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await registry.RegisterAsync(
                Scope(tenantId, projectId, http, "Register codebase target"),
                draft.Provider, draft.RepositoryId, draft.TargetBranch, draft.BaseCommitSha, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/codebase-targets/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> ListCodebaseTargetsAsync(
        Guid tenantId,
        Guid projectId,
        HttpContext http,
        ICodebaseRegistry registry,
        CancellationToken ct,
        bool includeRetired = false)
    {
        var scope = Scope(tenantId, projectId, http, "List codebase targets");
        return Results.Ok(includeRetired ? await registry.ListWithRetiredAsync(scope, ct) : await registry.ListAsync(scope, ct));
    }

    private static Task<IResult> AcceptCodebaseTargetAsync(
        Guid tenantId, Guid projectId, Guid targetId, RepositoryPointers pointers, HttpContext http, CancellationToken ct) =>
        ChangePointerAsync(() => pointers.AcceptAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new(targetId), ct));

    private static Task<IResult> RetireCodebaseTargetAsync(
        Guid tenantId, Guid projectId, Guid targetId, RepositoryPointers pointers, HttpContext http, CancellationToken ct) =>
        ChangePointerAsync(() => pointers.RetireAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new(targetId), ct));

    private static Task<IResult> RestoreCodebaseTargetAsync(
        Guid tenantId, Guid projectId, Guid targetId, RepositoryPointers pointers, HttpContext http, CancellationToken ct) =>
        ChangePointerAsync(() => pointers.RestoreAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new(targetId), ct));

    private static Task<IResult> MakeCodebaseTargetPrimaryAsync(
        Guid tenantId, Guid projectId, Guid targetId, RepositoryPointers pointers, HttpContext http, CancellationToken ct) =>
        ChangePointerAsync(() => pointers.MakePrimaryAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new(targetId), ct));

    private static async Task<IResult> ChangePointerAsync(Func<Task<CodebaseTargetView>> change)
    {
        try { return Results.Ok(await change()); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> ListChangeSetsAsync(
        Guid tenantId, Guid projectId, SourceControlReader reader, CancellationToken ct, Guid? workPackageId = null) =>
        Results.Ok(await reader.ListChangeSetsAsync(new(tenantId), new(projectId),
            workPackageId is { } id ? new WorkPackageId(id) : null, ct));

    private static async Task<IResult> ListIntegrationQueueAsync(
        Guid tenantId, Guid projectId, SourceControlReader reader, CancellationToken ct) =>
        Results.Ok(await reader.ListQueueAsync(new(tenantId), new(projectId), ct));

    private static async Task<IResult> RecordChangeSetAsync(
        Guid tenantId, Guid projectId, [FromBody] ChangeSetDraft draft,
        ICodebaseRegistry registry, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await registry.RecordChangeSetAsync(Scope(tenantId, projectId, http, "Record change set"), draft, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/change-sets/{id}", new { id });
        }
        catch (ProhibitedContentException ex) { return Results.UnprocessableEntity(new { error = ex.Message, reasons = ex.Reasons }); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> CreateCampaignAsync(
        Guid tenantId, Guid projectId, [FromBody] CampaignDraft draft,
        ICampaignCoordinator coordinator, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await coordinator.CreateAsync(Scope(tenantId, projectId, http, "Create campaign"), draft, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/campaigns/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> ListCampaignsAsync(
        Guid tenantId, Guid projectId, ICoordinationRepository repository, CancellationToken ct)
    {
        var tenant = new TenantId(tenantId);
        var campaigns = await repository.ListCampaignsByProjectAsync(tenant, new ProjectId(projectId), ct);
        var pins = await repository.ListPinsByCampaignsAsync(tenant, campaigns.Select(c => c.Id).ToList(), ct);
        var pinsByCampaign = pins.GroupBy(pin => pin.CampaignId).ToDictionary(group => group.Key, group => group.ToList());
        return Results.Ok(campaigns.Select(c => new
        {
            id = c.Id.Value,
            baselineId = c.BaselineId,
            objective = c.Objective,
            executionMode = c.ExecutionMode,
            status = c.Status.ToString(),
            version = c.Version,
            createdAt = c.CreatedAt,
            updatedAt = c.UpdatedAt,
            pins = (pinsByCampaign.TryGetValue(c.Id, out var campaignPins) ? campaignPins : [])
                .Select(pin => new
                {
                    codebaseTargetId = pin.TargetId.Value,
                    provider = pin.Provider,
                    repositoryId = pin.RepositoryId,
                    targetBranch = pin.TargetBranch,
                    baseCommitSha = pin.BaseCommitSha,
                }),
        }));
    }

    private static async Task<IResult> ListPackagesAsync(
        Guid tenantId, Guid projectId, Guid campaignId, IWorkStatusReader status, HttpContext http, CancellationToken ct)
    {
        try
        {
            var packages = await status.ListWorkPackagesAsync(
                Scope(tenantId, projectId, http, "List work packages"), campaignId, ct);
            return Results.Ok(packages.Select(MapWorkStatus));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> GetPlanStatusAsync(
        Guid tenantId, Guid projectId, IWorkStatusReader status, HttpContext http, CancellationToken ct)
    {
        var plan = await status.GetPlanStatusAsync(Scope(tenantId, projectId, http, "Get plan status"), ct);
        return Results.Ok(new
        {
            currentPlanVersion = plan.CurrentPlanVersion,
            currentVersion = plan.CurrentVersion,
            currentBaselineId = plan.CurrentBaselineId,
            lockedAt = plan.LockedAt,
            campaigns = plan.Campaigns.Select(c => new
            {
                id = c.Id,
                baselineId = c.BaselineId,
                planVersion = c.PlanVersion,
                version = c.Version,
                onCurrentPlan = c.OnCurrentPlan,
                status = c.Status,
                objective = c.Objective,
            }),
            approvedRevisionDrift = (plan.ApprovedRevisionDrift ?? Array.Empty<ApprovedRevisionDrift>())
                .Select(drift => new
                {
                    itemId = drift.ItemId,
                    key = drift.Key,
                    lockedRevisionId = drift.LockedRevisionId,
                    approvedRevisionId = drift.ApprovedRevisionId,
                    instruction = "A newer approved revision exists. Agents keep implementing the locked revision until a person locks the next plan version.",
                }),
        });
    }

    private static async Task<IResult> GetWorkStatusAsync(
        Guid tenantId, Guid projectId, Guid workPackageId, IWorkStatusReader status, HttpContext http, CancellationToken ct)
    {
        try
        {
            var view = await status.GetWorkStatusAsync(Scope(tenantId, projectId, http, "Get work status"), workPackageId, ct);
            return Results.Ok(MapWorkStatus(view));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static object MapWorkStatus(WorkPackageStatusView p) => new
    {
        id = p.Id,
        campaignId = p.CampaignId,
        baselineId = p.BaselineId,
        planVersion = p.PlanVersion,
        version = p.Version,
        planNote = p.PlanNote,
        onCurrentPlan = p.OnCurrentPlan,
        key = p.Key,
        objective = p.Objective,
        status = p.Status,
        canProgress = p.CanProgress,
        blockedReason = p.BlockedReason,
        implementsRevisionIds = p.ImplementsRevisionIds,
        workItemIds = p.WorkItemIds,
        specTopics = p.SpecTopics,
        unscoped = p.Unscoped,
        executionLocation = p.ExecutionLocation,
        provider = p.Provider,
        dependsOnPackageIds = p.DependsOnPackageIds ?? Array.Empty<Guid>(),
        assignedRuntimeId = p.AssignedRuntimeId,
        contextSnapshotId = p.ContextSnapshotId,
        snapshotRevisionIds = p.SnapshotRevisionIds ?? Array.Empty<Guid>(),
        continuationWorkPackageId = p.ContinuationWorkPackageId,
        revisionDrift = (p.RevisionDrift ?? Array.Empty<ApprovedRevisionDrift>()).Select(drift => new
        {
            itemId = drift.ItemId,
            key = drift.Key,
            lockedRevisionId = drift.LockedRevisionId,
            approvedRevisionId = drift.ApprovedRevisionId,
            instruction = "Keep implementing the locked revision. A person must lock before execution follows the newer approved revision.",
        }),
        integrations = p.Integrations ?? Array.Empty<WorkIntegrationView>(),
        findings = p.Findings ?? Array.Empty<WorkFindingView>(),
        latestWorkthrough = p.LatestWorkthrough is null ? null : new
        {
            id = p.LatestWorkthrough.Id,
            workPackageId = p.LatestWorkthrough.WorkPackageId,
            recordedBy = p.LatestWorkthrough.RecordedBy,
            kind = p.LatestWorkthrough.Kind,
            outcome = p.LatestWorkthrough.Outcome,
            whatSucceeded = p.LatestWorkthrough.WhatSucceeded,
            blockedReason = p.LatestWorkthrough.BlockedReason,
            steps = p.LatestWorkthrough.Steps,
            changeSetId = p.LatestWorkthrough.ChangeSetId,
            recordedAt = p.LatestWorkthrough.RecordedAt,
        },
    };

    private static async Task<IResult> ListRuntimesAsync(
        Guid tenantId, Guid projectId, ICoordinationRepository repository, CancellationToken ct)
    {
        var runtimes = await repository.ListRuntimesByProjectAsync(
            new TenantId(tenantId), new ProjectId(projectId), ct);
        return Results.Ok(runtimes.Select(r => new
        {
            id = r.Id.Value,
            principalId = r.PrincipalId.Value,
            runtimeClass = r.RuntimeClass,
            protocolVersion = r.ProtocolVersion,
            executionLocation = r.ExecutionLocation.ToString(),
            provider = r.Provider,
            workspaceProvider = r.WorkspaceProvider,
            billingMeter = r.BillingMeter,
            capabilities = r.Capabilities,
            status = r.Status.ToString(),
            lastHeartbeatAt = r.LastHeartbeatAt,
            createdAt = r.CreatedAt,
        }));
    }

    private static async Task<IResult> ListStopsAsync(Guid tenantId, Guid projectId, AgentStops stops, CancellationToken ct) =>
        Results.Ok(await stops.ListAsync(new(tenantId), new(projectId), ct));

    private static async Task<IResult> StopAgentAsync(
        Guid tenantId, Guid projectId, [FromBody] AgentStopRequest request, AgentStops stops, HttpContext http, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await stops.StopAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new PrincipalId(request.AgentId), request.Reason, ct));
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> LetAgentWorkAgainAsync(
        Guid tenantId, Guid projectId, Guid stopId, AgentStops stops, HttpContext http, CancellationToken ct)
    {
        try
        {
            await stops.LetWorkAgainAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), stopId, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> TransitionCampaignAsync(
        Guid tenantId, Guid projectId, Guid campaignId, [FromBody] TransitionCommand command,
        ICampaignCoordinator coordinator, HttpContext http, CancellationToken ct)
    {
        try
        {
            var decision = await coordinator.TransitionAsync(
                Scope(tenantId, projectId, http, "Transition campaign"), campaignId, command, ct);
            return Results.Ok(decision);
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> RegisterRuntimeAsync(
        Guid tenantId, Guid projectId, [FromBody] RuntimeRegistration registration,
        IRuntimeRegistry registry, HttpContext http, CancellationToken ct)
    {
        // The runtime is the caller's own, as with register_runtime over MCP. An empty id means "me".
        if (AgentRuntimeOwnership.IsAgent(http))
        {
            var caller = AuthenticatedPrincipal.GetId(http).Value;
            if (registration.AgentPrincipalId != Guid.Empty && registration.AgentPrincipalId != caller)
                return AgentRuntimeOwnership.Forbidden(AgentRuntimeOwnership.OtherAgentsName);
            registration = registration with { AgentPrincipalId = caller };
        }

        try
        {
            var id = await registry.RegisterAsync(Scope(tenantId, projectId, http, "Register runtime"), registration, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/runtimes/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> HeartbeatRuntimeAsync(
        Guid tenantId, Guid projectId, Guid runtimeId,
        IRuntimeRegistry registry, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, runtimeId, ct) is { } refused)
            return refused;

        try
        {
            await registry.HeartbeatAsync(Scope(tenantId, projectId, http, "Runtime heartbeat"), runtimeId, DateTimeOffset.UtcNow, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> RevokeRuntimeAsync(
        Guid tenantId, Guid projectId, Guid runtimeId,
        IRuntimeRegistry registry, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        // A person may revoke any runtime in the project (Studio's Agents page does). An agent may
        // revoke only its own, so it cannot disconnect another agent and expire that agent's leases.
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, runtimeId, ct) is { } refused)
            return refused;

        try
        {
            await registry.RevokeAsync(Scope(tenantId, projectId, http, "Revoke runtime"), runtimeId, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> CreatePackageAsync(
        Guid tenantId, Guid projectId, [FromBody] PackageDraft draft,
        IParticipationScheduler scheduler, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await scheduler.CreatePackageAsync(Scope(tenantId, projectId, http, "Create work package"), draft, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/packages/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> AssignPackageAsync(
        Guid tenantId, Guid projectId, Guid workPackageId, [FromBody] AssignPackageRequest request,
        IParticipationScheduler scheduler, HttpContext http, CancellationToken ct)
    {
        try
        {
            var assignment = await scheduler.AssignAsync(
                Scope(tenantId, projectId, http, "Assign work package"), workPackageId, request.RuntimeId, ct);
            return Results.Created(
                $"/tenants/{tenantId}/projects/{projectId}/coordination/packages/{workPackageId}",
                assignment);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> OfferParticipationAsync(
        Guid tenantId, Guid projectId, [FromBody] OfferDraft draft,
        IParticipationScheduler scheduler, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, draft.RuntimeId, ct) is { } refused)
            return refused;

        try
        {
            var id = await scheduler.OfferAsync(Scope(tenantId, projectId, http, "Offer participation"), draft, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/offers/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> DecideOfferAsync(
        Guid tenantId, Guid projectId, Guid offerId, [FromBody] DecideRequest request,
        IParticipationScheduler scheduler, HttpContext http, CancellationToken ct)
    {
        try
        {
            var decision = await scheduler.DecideAsync(
                Scope(tenantId, projectId, http, "Decide participation"), offerId, request.Accept, ct);
            return Results.Ok(decision);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (UnauthorizedTenantException ex) { return AgentRuntimeOwnership.Forbidden(ex.Message); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> ListActiveLeasesAsync(
        Guid tenantId, Guid projectId, ICoordinationRepository repository, CancellationToken ct)
    {
        var leases = await repository.ListActiveLeasesByProjectAsync(
            new TenantId(tenantId), new ProjectId(projectId), ct);
        return Results.Ok(leases.Select(l => new
        {
            id = l.Id.Value,
            workPackageId = l.WorkPackageId.Value,
            runtimeId = l.RuntimeId.Value,
            resourceScope = l.ResourceScope,
            fence = l.Fence,
            expiresAt = l.ExpiresAt,
            state = l.Status.ToString(),
            createdAt = l.CreatedAt,
        }));
    }

    private static async Task<IResult> ListChannelsAsync(
        Guid tenantId,
        Guid projectId,
        ICoordinationRepository repository,
        CancellationToken ct)
    {
        var channels = await repository.ListChannelsByProjectAsync(
            new TenantId(tenantId), new ProjectId(projectId), ct);
        return Results.Ok(channels
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new
            {
                id = c.Id.Value,
                campaignId = c.CampaignId?.Value,
                workPackageId = c.WorkPackageId?.Value,
                channelType = c.ChannelType,
                visibility = c.Visibility,
                sequenceHighWatermark = c.SequenceHighWatermark,
                createdAt = c.CreatedAt,
            }));
    }

    private static async Task<IResult> AcquireLeaseAsync(
        Guid tenantId, Guid projectId, [FromBody] LeaseRequest request,
        ILeaseAuthority leases, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, request.RuntimeId, ct) is { } refused)
            return refused;

        try
        {
            var lease = await leases.AcquireAsync(Scope(tenantId, projectId, http, "Acquire lease"), request, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/leases/{lease.Id}", lease);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> RenewLeaseAsync(
        Guid tenantId, Guid projectId, Guid leaseId, [FromBody] RenewLeaseRequest request,
        [FromHeader(Name = "X-Runtime-Id")] Guid? runtimeId,
        ILeaseAuthority leases, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, runtimeId ?? Guid.Empty, ct) is { } refused)
            return refused;

        try
        {
            var lease = await leases.RenewAsync(
                Scope(tenantId, projectId, http, "Renew lease"), leaseId, request.ExpectedFence, request.ExpiresAt, runtimeId ?? Guid.Empty, ct);
            return Results.Ok(lease);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> ReleaseLeaseAsync(
        Guid tenantId, Guid projectId, Guid leaseId, [FromBody] ReleaseLeaseRequest request,
        [FromHeader(Name = "X-Runtime-Id")] Guid? runtimeId,
        ILeaseAuthority leases, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, runtimeId ?? Guid.Empty, ct) is { } refused)
            return refused;

        try
        {
            await leases.ReleaseAsync(
                Scope(tenantId, projectId, http, "Release lease"), leaseId, request.ExpectedFence, runtimeId ?? Guid.Empty, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> OpenChannelAsync(
        Guid tenantId, Guid projectId, [FromBody] ChannelDraft draft,
        ICoordinationChannels channels, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await channels.OpenAsync(
                Scope(tenantId, projectId, http, "Open channel"),
                draft.ChannelType, draft.CampaignId, draft.WorkPackageId, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/channels/{id}", new { id });
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> SendMessageAsync(
        Guid tenantId, Guid projectId, Guid channelId,
        [FromHeader(Name = "X-Runtime-Id")] Guid runtimeId,
        [FromBody] MessageDraft draft,
        ICoordinationChannels channels, ICoordinationRepository repository, HttpContext http, CancellationToken ct)
    {
        // The message names its sender's runtime, so it must be the sender's own.
        if (await AgentRuntimeOwnership.RefuseOtherAgentsRuntimeAsync(http, repository, tenantId, projectId, runtimeId, ct) is { } refused)
            return refused;

        try
        {
            var effective = draft with { ChannelId = channelId };
            var message = await channels.SendAsync(
                Scope(tenantId, projectId, http, "Send coordination message"), runtimeId, effective, ct);
            return Results.Ok(message);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> ReplayMessagesAsync(
        Guid tenantId, Guid projectId, Guid channelId,
        [FromQuery] long afterSequence, [FromQuery] int limit,
        ICoordinationChannels channels, HttpContext http, CancellationToken ct)
    {
        try
        {
            var page = await channels.ReplayAsync(
                Scope(tenantId, projectId, http, "Replay messages"),
                channelId, afterSequence, limit <= 0 ? 50 : Math.Min(limit, 200), ct);
            return Results.Ok(new
            {
                messages = page.Items,
                items = page.Items,
                nextCursor = page.NextCursor,
            });
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> AcknowledgeAsync(
        Guid tenantId, Guid projectId, Guid channelId, [FromBody] CursorDraft draft,
        ICoordinationChannels channels, HttpContext http, CancellationToken ct)
    {
        try
        {
            await channels.AcknowledgeAsync(
                Scope(tenantId, projectId, http, "Acknowledge messages"),
                channelId, draft.ProcessedThroughSequence, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentOutOfRangeException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> NotifyChannelAsync(
        Guid tenantId, Guid projectId, Guid channelId, [FromBody] CursorDraft draft,
        ICoordinationChannels channels, HttpContext http, CancellationToken ct)
    {
        try
        {
            await channels.NotifyAsync(
                Scope(tenantId, projectId, http, "Notify coordination message"),
                channelId, draft.ProcessedThroughSequence, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentOutOfRangeException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> AcceptChannelAsync(
        Guid tenantId, Guid projectId, Guid channelId, [FromBody] CursorDraft draft,
        ICoordinationChannels channels, HttpContext http, CancellationToken ct)
    {
        try
        {
            await channels.AcceptAsync(
                Scope(tenantId, projectId, http, "Accept coordination message"),
                channelId, draft.ProcessedThroughSequence, ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentOutOfRangeException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> DeliveryAsync(
        Guid tenantId, Guid projectId, Guid channelId, [FromQuery] long through,
        ICoordinationChannels channels, HttpContext http, CancellationToken ct)
    {
        try
        {
            var delivery = await channels.DeliveryAsync(
                Scope(tenantId, projectId, http, "Read coordination delivery"),
                channelId, through, ct);
            return Results.Ok(delivery);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentOutOfRangeException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> EnqueueIntegrationAsync(
        Guid tenantId, Guid projectId, [FromBody] QueueDraft draft,
        IIntegrationQueue queue, HttpContext http, CancellationToken ct)
    {
        try
        {
            var id = await queue.EnqueueAsync(
                Scope(tenantId, projectId, http, "Enqueue integration"),
                draft.ChangeSetId, draft.IdempotencyKey, ct);
            return Results.Created($"/tenants/{tenantId}/projects/{projectId}/coordination/integration-queue/{id}", new { id });
        }
        catch (UnauthorizedTenantException ex) { return AgentRuntimeOwnership.Forbidden(ex.Message); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> RecordIntegrationStageAsync(
        Guid tenantId, Guid projectId, Guid queueItemId, [FromBody] IntegrationStageRequest request,
        IIntegrationQueue queue, HttpContext http, CancellationToken ct)
    {
        try
        {
            var decision = await queue.RecordStageAsync(
                Scope(tenantId, projectId, http, "Record integration stage"),
                queueItemId, request.Stage, request.Note, ct);
            return Results.Ok(decision);
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> RejectIntegrationAsync(
        Guid tenantId, Guid projectId, Guid queueItemId, [FromBody] RejectIntegrationRequest request,
        IIntegrationQueue queue, HttpContext http, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await queue.RejectAsync(
                Scope(tenantId, projectId, http, "Reject integration"), queueItemId, request.Reason, ct));
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> DecideIntegrationAsync(
        Guid tenantId, Guid projectId, Guid queueItemId, [FromBody] DecideIntegrationRequest request,
        IIntegrationQueue queue, HttpContext http, CancellationToken ct)
    {
        try
        {
            var decision = await queue.DecideAsync(
                Scope(tenantId, projectId, http, "Decide integration"),
                queueItemId, request.ExpectedFence, ct);
            return Results.Ok(decision);
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
    }

    private static async Task<IResult> GetMcpDirectoryAsync(
        Guid tenantId, Guid projectId, IProjectMcpDirectory directory, HttpContext http, CancellationToken ct)
    {
        var scope = Scope(tenantId, projectId, http, "MCP directory");
        var serviceRef = await directory.GetServiceRefAsync(scope, ct);
        var capabilities = await directory.DiscoverCapabilitiesAsync(scope, ct);
        return Results.Ok(new { serviceRef, capabilities });
    }

    private static async Task<IResult> PrepareWorkspaceRefAsync(
        Guid tenantId, Guid projectId, [FromBody] WorkspaceDraft draft,
        IExternalWorkspaceProvider workspaces, HttpContext http, CancellationToken ct)
    {
        try
        {
            var reference = await workspaces.PrepareReferenceAsync(
                Scope(tenantId, projectId, http, "Prepare workspace reference"),
                draft.WorkPackageId, draft.BaseCommitSha, ct);
            return Results.Ok(new { reference });
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private sealed record DecideRequest(bool Accept);
    private sealed record AssignPackageRequest(Guid RuntimeId);
    private sealed record RenewLeaseRequest(long ExpectedFence, DateTimeOffset ExpiresAt);
    private sealed record ReleaseLeaseRequest(long ExpectedFence);
    private sealed record DecideIntegrationRequest(long ExpectedFence);
    private sealed record IntegrationStageRequest(string Stage, string Note);
    private sealed record RejectIntegrationRequest(string Reason);
}

public sealed record PlanLockItemResponse(
    Guid ItemId, string Key, string Title, string TypeId, Guid RevisionId, int RevisionNumber, string? ParentKey);
public sealed record PlanLockBlockerResponse(string Key, string Reason);
public sealed record PlanDriftResponse(
    bool HasDrift,
    Guid? LastBaselineId,
    int? LastPlanVersion,
    IReadOnlyList<string> AddedKeys,
    IReadOnlyList<string> RemovedKeys,
    IReadOnlyList<string> ChangedKeys,
    IReadOnlyList<string> StaleWorkLinkKeys,
    IReadOnlyList<Guid> ActiveCampaignIdsOnPriorBaselines);
public sealed record PlanLockPreviewResponse(
    bool CanLock,
    IReadOnlyList<PlanLockItemResponse> Items,
    IReadOnlyList<PlanLockBlockerResponse> Blockers,
    int CurrentPlanVersion,
    int NextPlanVersion,
    PlanDriftResponse Drift,
    string? CurrentVersion,
    PlanVersionAdvice? Advice);
