using DevWeave.Application.Abstractions;
using DevWeave.Application.Agents;
using DevWeave.Api.Security;
using DevWeave.Contracts.Activities.V1;
using DevWeave.Contracts.Agents.V1;
using DevWeave.Domain.Activities;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Mcp.Protocol;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// Agent principal and context-package REST surface for Slice 8 (SRS AGT-001..AGT-005, AGT-010,
/// AGT-013). Registration reuses the standard principal identity with <see cref="PrincipalType.AiAgent"/>,
/// capabilities are governed by an approve-then-active grant lifecycle, context assembly is
/// authorization-first, and executions are recorded as append-only provenance activities.
/// </summary>
public static class AgentEndpoints
{
    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}")
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapPost("/agents", RegisterAgentAsync);
        group.MapGet("/agents", ListAgentsAsync);
        group.MapPut("/agents/{agentId:guid}/alias", AssignAliasAsync);
        group.MapPost("/agents/{agentId:guid}/credentials", IssueCredentialAsync);
        group.MapGet("/agents/{agentId:guid}/credentials", ListCredentialsAsync);
        group.MapPost("/agents/{agentId:guid}/credentials/{credentialId:guid}/revoke", RevokeCredentialAsync);
        group.MapPost("/agents/{agentId:guid}/credentials/{credentialId:guid}/disable", DisableCredentialAsync);
        group.MapPost("/agents/{agentId:guid}/credentials/{credentialId:guid}/enable", EnableCredentialAsync);
        group.MapPost("/agents/{agentId:guid}/credentials/{credentialId:guid}/rotate", RotateCredentialAsync);
        group.MapGet("/agents/{agentId:guid}/grants", ListGrantsAsync);
        group.MapPost("/agent-credentials/{credentialId:guid}/test", TestCredentialAsync);
        group.MapPost("/agents/{agentId:guid}/connection-check", CheckConnectionAsync);
        group.MapPost("/agents/connect", ConnectAgentAsync);
        group.MapPost("/agent-grants", GrantCapabilityAsync);
        group.MapPost("/agent-grants/{grantId:guid}/approve", ApproveGrantAsync);
        group.MapPost("/agent-grants/{grantId:guid}/revoke", RevokeGrantAsync);

        var agentGroup = endpoints.MapGroup("/tenants/{tenantId:guid}")
            .RequireAuthorization(ApiAuthorizationPolicies.Agent);
        agentGroup.MapGet("/agents/{agentId:guid}/capabilities", DiscoverCapabilitiesAsync);
        agentGroup.MapPost(
            "/projects/{projectId:guid}/agents/{agentId:guid}/context-packages",
            AssembleContextPackageAsync);
        agentGroup.MapPost("/projects/{projectId:guid}/agent-executions", RecordExecutionAsync);

        return endpoints;
    }

    private static async Task<IResult> RegisterAgentAsync(
        Guid tenantId,
        RegisterAgentRequest request,
        RegisterAgent useCase,
        CancellationToken ct)
    {
        var agent = await useCase.ExecuteAsync(new TenantId(tenantId), request.Email, ct);

        return Results.Created(
            $"/tenants/{tenantId}/agents/{agent.Id}",
            MapAgent(agent));
    }

    /// <summary>
    /// Owner-side key test. Runs the exchange and one MCP initialize call server-side, where the real
    /// identity is known, and reports which stage failed. The anonymous exchange keeps its opaque 401.
    /// </summary>
    private static async Task<IResult> TestCredentialAsync(
        Guid tenantId,
        Guid credentialId,
        TestAgentCredentialRequest request,
        DiagnoseAgentCredential diagnose,
        IAccessTokenService tokens,
        McpServer mcp,
        IAgentGrantRepository grants,
        HttpContext http,
        CancellationToken ct)
    {
        var tenant = new TenantId(tenantId);
        var diagnosis = await diagnose.ExecuteAsync(tenant, new AgentCredentialId(credentialId), request.Secret, ct);
        var stages = diagnosis.Stages.Select(s => new KeyTestStageResponse(s.Name, s.Status, s.Detail)).ToList();

        if (!diagnosis.Passed || diagnosis.Agent is null)
            return Results.Ok(new KeyTestResponse(false, diagnosis.Agent?.Id.Value, stages));

        var agent = diagnosis.Agent;

        try
        {
            tokens.Issue(agent.TenantId, agent.Id, agent.Type, TimeSpan.FromMinutes(1));
            stages.Add(new("token", "passed", "A short-lived access token was issued."));
        }
        catch (Exception)
        {
            stages.Add(new("token", "failed", "The server could not issue an access token. Check the Auth signing key configuration."));
            stages.Add(new("mcp-initialize", "skipped", "Not checked because an earlier stage failed."));
            stages.Add(new("grants", "skipped", "Not checked because an earlier stage failed."));
            return Results.Ok(new KeyTestResponse(false, agent.Id.Value, stages));
        }

        if (request.ProjectId is not { } projectGuid)
        {
            stages.Add(new("mcp-initialize", "skipped", "Select a project to test the MCP initialize call."));
            stages.Add(new("grants", "skipped", "Select a project to check grants."));
            return Results.Ok(new KeyTestResponse(true, agent.Id.Value, stages));
        }

        var projectId = new ProjectId(projectGuid);
        var scope = new AuthorizedScope(tenant, agent.Id, projectId, "MCP key test", http.TraceIdentifier);
        var response = await mcp.HandleRequestAsync(scope, Guid.Empty, new JsonRpcRequest("2.0", 1, McpMethods.Initialize, null), ct);
        var initialized = response.Error is null;
        stages.Add(initialized
            ? new("mcp-initialize", "passed", "The MCP server answered initialize for this agent.")
            : new("mcp-initialize", "failed", $"MCP initialize was refused: {response.Error!.Message}"));

        var now = DateTimeOffset.UtcNow;
        var active = (await grants.ListForAgentAsync(tenant, agent.Id, ct))
            .Where(g => g.IsActive(now) && g.CoversProject(projectId))
            .Select(g => g.Capability.ToString())
            .Distinct()
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();
        stages.Add(active.Count > 0
            ? new("grants", "passed", $"Active grants for this project: {string.Join(", ", active)}.")
            : new("grants", "failed", "This agent has no active grants for the project. Approve a Planning or Execution preset first."));

        return Results.Ok(new KeyTestResponse(initialized && active.Count > 0, agent.Id.Value, stages));
    }

    /// <summary>
    /// Owner-side connection check that needs no secret: is the agent active, does it have a usable key, is it
    /// a member of the project and does it hold an approved grant, and does MCP answer for it. Works for keys
    /// issued long ago, which Test this key cannot check because the secret is gone.
    /// </summary>
    private static async Task<IResult> CheckConnectionAsync(
        Guid tenantId,
        Guid agentId,
        CheckAgentConnectionRequest request,
        CheckAgentConnection check,
        McpServer mcp,
        HttpContext http,
        CancellationToken ct)
    {
        var tenant = new TenantId(tenantId);
        var projectId = new ProjectId(request.ProjectId);
        var result = await check.ExecuteAsync(tenant, new PrincipalId(agentId), projectId, ct);
        var stages = result.Stages.Select(s => new KeyTestStageResponse(s.Name, s.Status, s.Detail)).ToList();

        if (result.Agent is not null)
        {
            var scope = new AuthorizedScope(tenant, result.Agent.Id, projectId, "MCP connection check", http.TraceIdentifier);
            var response = await mcp.HandleRequestAsync(scope, Guid.Empty, new JsonRpcRequest("2.0", 1, McpMethods.Initialize, null), ct);
            var mcpStage = response.Error is null
                ? new KeyTestStageResponse("mcp-initialize", "passed", "The MCP server answered initialize for this agent.")
                : new KeyTestStageResponse("mcp-initialize", "failed", $"MCP initialize was refused: {response.Error.Message}");
            // Keep the secret note last: it is advice, not a check.
            var secretAt = stages.FindIndex(s => s.Name == "secret");
            stages.Insert(secretAt >= 0 ? secretAt : stages.Count, mcpStage);
        }

        var ok = result.Passed && stages.All(s => s.Status != "failed");
        return Results.Ok(new KeyTestResponse(ok, result.Agent?.Id.Value, stages));
    }

    /// <summary>
    /// Connects an agent to a project in one all-or-nothing step: creates the agent when asked, adds it to the tenant
    /// and project, proposes and approves the preset's grants, and issues a key. The caller must be able to approve
    /// grants (tenant Owner or Admin); if any step fails nothing is left behind.
    /// </summary>
    private static async Task<IResult> ConnectAgentAsync(
        Guid tenantId,
        ConnectAgentRequest request,
        ConnectAgent useCase,
        HttpContext http,
        CancellationToken ct)
    {
        if (!AgentPresets.TryGet(request.Preset, out var capabilities))
            return Results.BadRequest(new AgentError("invalid-preset", $"Preset must be one of: {string.Join(", ", AgentPresets.Names)}."));

        try
        {
            var connection = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                AuthenticatedPrincipal.GetId(http),
                new ConnectAgentCommand(
                    request.AgentId is { } id ? new PrincipalId(id) : null,
                    request.NewAgentEmail,
                    new ProjectId(request.ProjectId),
                    capabilities,
                    request.ClassificationCeiling,
                    request.Label?.Trim() ?? string.Empty,
                    request.ExpiresAt),
                ct);

            var credential = connection.Credential.Credential;
            return Results.Created(
                $"/tenants/{tenantId}/agents/{connection.Agent.Id}",
                new AgentConnectedResponse(
                    MapAgent(connection.Agent),
                    connection.AgentCreated,
                    request.Preset.Trim(),
                    MapCredential(connection.Credential),
                    connection.Grants.Select(MapGrant).ToList(),
                    $"/tenants/{tenantId}/agent-credentials/{credential.Id}/authenticate",
                    $"/tenants/{tenantId}/projects/{request.ProjectId}/mcp/rpc"));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new AgentError("invalid-request", ex.Message));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            return Results.Conflict(new AgentError("agent-conflict", "The agent or its membership conflicts with existing data; an agent with this email may already exist."));
        }
    }

    private static async Task<IResult> ListAgentsAsync(
        Guid tenantId,
        ListAgents useCase,
        CancellationToken ct)
    {
        var agents = await useCase.ExecuteAsync(new TenantId(tenantId), ct);
        return Results.Ok(agents.Select(MapAgent).ToList());
    }

    private static async Task<IResult> AssignAliasAsync(
        Guid tenantId,
        Guid agentId,
        AssignAgentAliasRequest request,
        AssignAgentAlias useCase,
        HttpContext http,
        CancellationToken ct)
    {
        try
        {
            var agent = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                AuthenticatedPrincipal.GetId(http),
                request.Alias,
                ct);
            return Results.Ok(MapAgent(agent));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new AgentError("invalid-alias", ex.Message));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> IssueCredentialAsync(
        Guid tenantId,
        Guid agentId,
        IssueAgentCredentialRequest request,
        IssueAgentCredential useCase,
        HttpContext http,
        CancellationToken ct)
    {
        try
        {
            var issued = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                request.Label,
                request.ExpiresAt,
                ct,
                AuthenticatedPrincipal.GetId(http));

            return Results.Created(
                $"/tenants/{tenantId}/agents/{agentId}/credentials/{issued.Credential.Id}",
                MapCredential(issued));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
    }

    private static async Task<IResult> RevokeCredentialAsync(
        Guid tenantId,
        Guid agentId,
        Guid credentialId,
        RevokeAgentCredentialRequest request,
        HttpContext http,
        RevokeAgentCredential useCase,
        CancellationToken ct)
    {
        try
        {
            var credential = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                new AgentCredentialId(credentialId),
                AuthenticatedPrincipal.GetId(http),
                ct);

            return Results.Ok(MapCredentialView(credential));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> DisableCredentialAsync(
        Guid tenantId,
        Guid agentId,
        Guid credentialId,
        DisableAgentCredentialRequest request,
        HttpContext http,
        DisableAgentCredential useCase,
        CancellationToken ct)
    {
        try
        {
            var credential = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                new AgentCredentialId(credentialId),
                AuthenticatedPrincipal.GetId(http),
                ct);

            return Results.Ok(MapCredentialView(credential));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> EnableCredentialAsync(
        Guid tenantId,
        Guid agentId,
        Guid credentialId,
        EnableAgentCredentialRequest request,
        HttpContext http,
        EnableAgentCredential useCase,
        CancellationToken ct)
    {
        try
        {
            var credential = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                new AgentCredentialId(credentialId),
                AuthenticatedPrincipal.GetId(http),
                ct);

            return Results.Ok(MapCredentialView(credential));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> RotateCredentialAsync(
        Guid tenantId,
        Guid agentId,
        Guid credentialId,
        RotateAgentCredentialRequest request,
        HttpContext http,
        RotateAgentCredential useCase,
        CancellationToken ct)
    {
        try
        {
            var issued = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                new AgentCredentialId(credentialId),
                AuthenticatedPrincipal.GetId(http),
                request.ExpiresAt,
                ct);

            return Results.Created(
                $"/tenants/{tenantId}/agents/{agentId}/credentials/{issued.Credential.Id}",
                MapCredential(issued));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> ListCredentialsAsync(
        Guid tenantId,
        Guid agentId,
        ListAgentCredentials useCase,
        CancellationToken ct)
    {
        try
        {
            var credentials = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(agentId),
                ct);

            return Results.Ok(credentials.Select(MapCredentialView).ToList());
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> ListGrantsAsync(
        Guid tenantId,
        Guid agentId,
        ListAgentGrants useCase,
        CancellationToken ct)
    {
        try
        {
            var grants = await useCase.ExecuteAsync(new TenantId(tenantId), new PrincipalId(agentId), ct);
            return Results.Ok(grants.Select(MapGrant).ToList());
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> GrantCapabilityAsync(
        Guid tenantId,
        GrantAgentCapabilityRequest request,
        GrantAgentCapability useCase,
        HttpContext http,
        CancellationToken ct)
    {
        try
        {
            var grant = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new PrincipalId(request.AgentId),
                request.ProjectId is { } projectId ? new ProjectId(projectId) : null,
                request.Capability,
                request.ExpiresAt,
                request.ClassificationCeiling,
                ct,
                AuthenticatedPrincipal.GetId(http));

            return Results.Created(
                $"/tenants/{tenantId}/agent-grants/{grant.Id}",
                MapGrant(grant));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
    }

    private static async Task<IResult> ApproveGrantAsync(
        Guid tenantId,
        Guid grantId,
        ApproveAgentGrantRequest request,
        HttpContext http,
        ApproveAgentGrant useCase,
        CancellationToken ct)
    {
        try
        {
            var grant = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new AgentGrantId(grantId),
                AuthenticatedPrincipal.GetId(http),
                ct);

            return Results.Ok(MapGrant(grant));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> RevokeGrantAsync(
        Guid tenantId,
        Guid grantId,
        RevokeAgentGrantRequest request,
        HttpContext http,
        RevokeAgentGrant useCase,
        CancellationToken ct)
    {
        try
        {
            var grant = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new AgentGrantId(grantId),
                AuthenticatedPrincipal.GetId(http),
                ct);

            return Results.Ok(MapGrant(grant));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> DiscoverCapabilitiesAsync(
        Guid tenantId,
        Guid agentId,
        HttpContext http,
        DiscoverAgentCapabilities useCase,
        CancellationToken ct)
    {
        if (!IsAgentSubject(http.User, agentId))
            return Results.NotFound();

        try
        {
            var discovery = await useCase.ExecuteAsync(new TenantId(tenantId), new PrincipalId(agentId), ct);

            return Results.Ok(new AgentDiscoveryResponse(
                discovery.Grants.Select(MapGrant).ToList(),
                discovery.PermittedSchemas
                    .Select(schema => new SchemaDiscoveryResponse(
                        schema.Id.Value, schema.Namespace, schema.Version, schema.Description))
                    .ToList(),
                discovery.PermittedRelationTypes
                    .Select(type => new RelationTypeDiscoveryResponse(type.Id.Value, type.Code, type.Name))
                    .ToList(),
                discovery.PermittedTools.Select(MapToolName).ToList()));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> AssembleContextPackageAsync(
        Guid tenantId,
        Guid projectId,
        Guid agentId,
        HttpContext http,
        AssembleContextPackageRequest request,
        AssembleContextPackage useCase,
        CancellationToken ct)
    {
        if (!IsAgentSubject(http.User, agentId))
            return Results.NotFound();

        try
        {
            var package = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new ProjectId(projectId),
                CurrentAgent(http.User),
                request.TaskKey,
                request.IdempotencyKey,
                (request.ItemIds ?? Array.Empty<Guid>()).Select(itemId => new KnowledgeItemId(itemId)).ToList(),
                ct);

            return Results.Created(
                $"/tenants/{tenantId}/projects/{projectId}/context-packages/{package.Id}",
                MapPackage(package));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
        catch (ConflictException ex)
        {
            return Results.Conflict(new AgentError("agent-conflict", ex.Message));
        }
        catch (UnauthorizedTenantException ex)
        {
            return Results.Json(new AgentError("forbidden", ex.Message), statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> RecordExecutionAsync(
        Guid tenantId,
        Guid projectId,
        HttpContext http,
        RecordAgentExecutionRequest request,
        RecordAgentExecution useCase,
        CancellationToken ct)
    {
        try
        {
            var outputs = (request.Outputs ?? Array.Empty<ActivityOutputRequest>())
                .Select(o => new ActivityOutput(
                    new KnowledgeItemId(o.ItemId),
                    new KnowledgeRevisionId(o.RevisionId),
                    o.Position))
                .ToList();

            var activity = await useCase.ExecuteAsync(
                new TenantId(tenantId),
                new ProjectId(projectId),
                CurrentAgent(http.User),
                new ContextPackageId(request.ContextPackageId),
                request.Purpose,
                request.Status,
                request.StartedAt,
                request.EndedAt,
                request.Provider,
                request.Model,
                ct,
                request.ModelVersion,
                request.ConfigurationFingerprint,
                request.ToolFingerprint,
                request.ExternalRunReference,
                request.AuthorizationContext,
                outputs);

            return Results.Created(
                $"/tenants/{tenantId}/projects/{projectId}/agent-executions/{activity.Id}",
                new AgentExecutionResponse(
                    activity.Id.Value,
                    request.ContextPackageId,
                    activity.Status,
                    activity.StartedAt,
                    activity.EndedAt,
                    request.Provider,
                    request.Model,
                    request.ModelVersion));
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }

    private static bool IsAgentSubject(System.Security.Claims.ClaimsPrincipal user, Guid expectedAgentId) =>
        Guid.TryParse(user.FindFirst(AuthClaims.PrincipalId)?.Value, out var authenticatedAgentId) &&
        authenticatedAgentId == expectedAgentId;

    private static PrincipalId CurrentAgent(System.Security.Claims.ClaimsPrincipal user) =>
        new(Guid.Parse(user.FindFirst(AuthClaims.PrincipalId)!.Value));

    private static AgentResponse MapAgent(Principal agent) =>
        new(agent.Id.Value, agent.TenantId.Value, agent.Email, agent.Type, agent.IsActive, agent.Alias);

    private static AgentCredentialIssuedResponse MapCredential(AgentCredentialIssued issued) =>
        new(
            issued.Credential.Id.Value,
            issued.Credential.TenantId.Value,
            issued.Credential.AgentId.Value,
            issued.Credential.Label,
            issued.Credential.Status,
            issued.Credential.CreatedAt,
            issued.Credential.ExpiresAt,
            issued.PlainTextSecret);

    private static AgentCredentialResponse MapCredentialView(AgentCredential credential) =>
        new(
            credential.Id.Value,
            credential.TenantId.Value,
            credential.AgentId.Value,
            credential.Label,
            credential.Status,
            credential.CreatedAt,
            credential.ExpiresAt,
            credential.RevokedAt);

    private static AgentGrantResponse MapGrant(AgentGrant grant) =>
        new(
            grant.Id.Value,
            grant.TenantId.Value,
            grant.ProjectId?.Value,
            grant.AgentId.Value,
            grant.Capability,
            grant.ClassificationCeiling,
            grant.Status,
            grant.GrantedAt,
            grant.ExpiresAt,
            grant.ApprovedBy?.Value,
            grant.ApprovedAt,
            grant.RevokedBy?.Value,
            grant.RevokedAt);

    private static string MapToolName(AgentCapability capability) => capability switch
    {
        AgentCapability.ReadKnowledge => "read_knowledge",
        AgentCapability.WriteKnowledge => "write_knowledge",
        AgentCapability.AssembleContext => "assemble_context",
        AgentCapability.TraverseRelations => "traverse_relations",
        AgentCapability.ExecuteWorkflow => "execute_workflow",
        _ => capability.ToString(),
    };

    private static ContextPackageResponse MapPackage(ContextPackage package) =>
        new(
            package.Id.Value,
            package.TenantId.Value,
            package.ProjectId.Value,
            package.TaskKey,
            package.AgentId.Value,
            package.IdempotencyKey,
            package.CreatedAt,
            package.Entries
                .OrderBy(entry => entry.Position)
                .Select(entry => new ContextPackageEntryResponse(
                    entry.ItemId.Value,
                    entry.RevisionId.Value,
                    entry.Position,
                    entry.Representation))
                .ToList(),
            package.IsStale,
            package.StaleAt,
            package.StaleReason);
}
