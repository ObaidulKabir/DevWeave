using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Contracts.Identity.V1;
using DevWeave.Contracts.Lifecycle.V1;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Phase B control-plane readiness gate: two agent runtimes coordinate through DevWeave
/// against one external repository target without persisting source content.
/// </summary>
public sealed class TwoRuntimeCoordinationAcceptanceTests : IClassFixture<IdentityTestFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    private readonly IdentityTestFactory _factory;
    private readonly HttpClient _anon;

    public TwoRuntimeCoordinationAcceptanceTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
        _anon = _factory.CreateClient();
    }

    [Fact]
    public async Task PhaseB_two_runtimes_coordinate_on_one_repo_via_rest_and_mcp()
    {
        var tenant = await CreateTenantAsync("Coord Agency");
        var owner = await CreateOwnerAsync(tenant.Id, "lead@coord.test");
        var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);

        var profile = await CreateLifecycleProfileAsync(tenant.Id, "coord", "Coord", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "shared-repo", profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";

        var agentA = await CreateAgentAsync(tenant.Id, "agent-a@coord.test");
        var agentB = await CreateAgentAsync(tenant.Id, "agent-b@coord.test");
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentA.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentB.Id, owner.Id);
        var clientA = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentA.Id);
        var clientB = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentB.Id);

        // Lock plan baseline + register GitHub codebase target (references only).
        var draft = new BaselineDraft("Ship checkout", Array.Empty<ResourceRef>(), Array.Empty<Guid>(),
            new[] { "PR green", "No source in DevWeave" }, 1);

        // Nothing can be locked until a human-approved plan outline exists.
        var premature = await human.PostAsJsonAsync($"{basePath}/baselines", draft, Json);
        Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        var baselineResponse = await human.PostAsJsonAsync($"{basePath}/baselines", draft, Json);
        Assert.Equal(HttpStatusCode.Created, baselineResponse.StatusCode);
        var baselineId = (await baselineResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var targetResponse = await human.PostAsJsonAsync($"{basePath}/codebase-targets",
            new CodebaseTargetDraft("github", "acme/checkout", "main", "abc1234"), Json);
        Assert.Equal(HttpStatusCode.Created, targetResponse.StatusCode);
        var targetId = (await targetResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var campaignResponse = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, new[] { targetId }, "Coordinate checkout work", "Mediated", "camp-1"), Json);
        Assert.Equal(HttpStatusCode.Created, campaignResponse.StatusCode);
        var campaignId = (await campaignResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var activate = await human.PostAsJsonAsync($"{basePath}/campaigns/{campaignId}/transition",
            new TransitionCommand("Active", "start", 1, "activate-1"), Json);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);

        // Register two remote runtimes. Attestation is stored as the runtime session key,
        // which is unique across the database, so each test needs its own values.
        var runtimeSuffix = Guid.NewGuid().ToString("N");
        var runtimeAResponse = await clientA.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentA.Id, "laptop-a", "1.0", new[] { "code.write" }, $"attest-a-{runtimeSuffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, runtimeAResponse.StatusCode);
        var runtimeA = (await runtimeAResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var runtimeBResponse = await clientB.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentB.Id, "laptop-b", "1.0", new[] { "code.write" }, $"attest-b-{runtimeSuffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, runtimeBResponse.StatusCode);
        var runtimeB = (await runtimeBResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var packageAResponse = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "Payments API", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>()), Json);
        var packageBResponse = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "UI checkout", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>()), Json);
        Assert.Equal(HttpStatusCode.Created, packageAResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Created, packageBResponse.StatusCode);
        var packageA = (await packageAResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var packageB = (await packageBResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        // Exclusive leases with fencing.
        var leaseAResponse = await clientA.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packageA, runtimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-a"), Json);
        Assert.Equal(HttpStatusCode.Created, leaseAResponse.StatusCode);
        var leaseA = (await leaseAResponse.Content.ReadFromJsonAsync<LeaseView>(Json))!;

        var conflict = await clientB.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packageA, runtimeB, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-a-conflict"), Json);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var leaseBResponse = await clientB.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packageB, runtimeB, "paths:/ui", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-b"), Json);
        Assert.Equal(HttpStatusCode.Created, leaseBResponse.StatusCode);

        clientA.DefaultRequestHeaders.Remove("X-Runtime-Id");
        clientA.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeA.ToString());
        var renew = await clientA.PostAsJsonAsync($"{basePath}/leases/{leaseA.Id}/renew",
            new { expectedFence = leaseA.Fence, expiresAt = DateTimeOffset.UtcNow.AddHours(2) }, Json);
        Assert.Equal(HttpStatusCode.OK, renew.StatusCode);

        // Channel + MCP durable messaging with reconnect replay.
        var channelResponse = await human.PostAsJsonAsync($"{basePath}/channels",
            new ChannelDraft("Campaign", campaignId, null), Json);
        Assert.Equal(HttpStatusCode.Created, channelResponse.StatusCode);
        var channelId = (await channelResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        clientA.DefaultRequestHeaders.Remove("X-Runtime-Id");
        clientA.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeA.ToString());
        var init = await clientA.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{project.Id}/mcp/rpc",
            new JsonRpcRequest("2.0", 1, McpMethods.Initialize, null), Json);
        Assert.Equal(HttpStatusCode.OK, init.StatusCode);
        var initRpc = (await init.Content.ReadFromJsonAsync<JsonRpcResponse>(Json))!;
        Assert.Null(initRpc.Error);
        Assert.Contains(McpServer.ProtocolVersion, initRpc.Result!.ToString()!, StringComparison.Ordinal);

        var send = await clientA.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{project.Id}/mcp/rpc",
            new JsonRpcRequest("2.0", 2, McpMethods.CallTool, new
            {
                name = "send_project_message",
                arguments = new
                {
                    channelId,
                    messageType = "Status",
                    payload = new { note = "payments branch ready" },
                    idempotencyKey = "msg-1"
                }
            }), Json);
        Assert.Equal(HttpStatusCode.OK, send.StatusCode);
        var sendRpc = (await send.Content.ReadFromJsonAsync<JsonRpcResponse>(Json))!;
        Assert.Null(sendRpc.Error);

        clientB.DefaultRequestHeaders.Remove("X-Runtime-Id");
        clientB.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeB.ToString());
        var replay = await clientB.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{project.Id}/mcp/rpc",
            new JsonRpcRequest("2.0", 3, McpMethods.CallTool, new
            {
                name = "read_messages_after_cursor",
                arguments = new { channelId, afterSequence = 0, limit = 10 }
            }), Json);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayRpc = (await replay.Content.ReadFromJsonAsync<JsonRpcResponse>(Json))!;
        Assert.Null(replayRpc.Error);
        Assert.Contains("payments branch ready", replayRpc.Result!.ToString()!, StringComparison.Ordinal);

        // Change-set refs + integration queue (no source blobs).
        var changeSetResponse = await clientA.PostAsJsonAsync($"{basePath}/change-sets",
            new ChangeSetDraft(packageA, targetId, "github:pr/42", "def5678", new[] { "src/Payments/Api.cs" }), Json);
        Assert.Equal(HttpStatusCode.Created, changeSetResponse.StatusCode);
        var changeSetId = (await changeSetResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var queueResponse = await human.PostAsJsonAsync($"{basePath}/integration-queue",
            new QueueDraft(changeSetId, "queue-1"), Json);
        Assert.Equal(HttpStatusCode.Created, queueResponse.StatusCode);
        var queueId = (await queueResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var decide = await human.PostAsJsonAsync($"{basePath}/integration-queue/{queueId}/decide",
            new { expectedFence = 1L }, Json);
        Assert.Equal(HttpStatusCode.OK, decide.StatusCode);

        var workspace = await human.PostAsJsonAsync($"{basePath}/workspace-refs",
            new WorkspaceDraft(packageA, "abc1234"), Json);
        Assert.Equal(HttpStatusCode.OK, workspace.StatusCode);
        var workspaceBody = await workspace.Content.ReadAsStringAsync();
        Assert.Contains("workspace:", workspaceBody, StringComparison.Ordinal);
        Assert.DoesNotContain("class ", workspaceBody, StringComparison.Ordinal);

        // Source-exclusion assertion: no source-bearing payloads in coordination tables.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var messages = await db.CoordinationMessages.AsNoTracking().ToListAsync();
        Assert.DoesNotContain(messages, m =>
            m.PayloadJson.Contains("diff --git", StringComparison.OrdinalIgnoreCase) ||
            m.PayloadJson.Contains("```csharp", StringComparison.OrdinalIgnoreCase));
        Assert.All(await db.ChangeSets.AsNoTracking().ToListAsync(), cs =>
        {
            Assert.False(string.IsNullOrWhiteSpace(cs.CommitSha));
            Assert.DoesNotContain("\n+", cs.ProviderRef);
        });
    }

    [Fact]
    public async Task BUS_AC_06_one_campaign_coordinates_customer_and_recorded_managed_runtimes()
    {
        var tenant = await CreateTenantAsync($"Hybrid {Guid.NewGuid():N}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{Guid.NewGuid():N}@example.test");
        using var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"h{Guid.NewGuid():N}"[..12], "Coord", "1");
        var project = await CreateProjectAsync(tenant.Id, $"h{Guid.NewGuid():N}"[..12], profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";

        var agentA = await CreateAgentAsync(tenant.Id, $"ext-{Guid.NewGuid():N}@example.test");
        var agentB = await CreateAgentAsync(tenant.Id, $"managed-{Guid.NewGuid():N}@example.test");
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentA.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentB.Id, owner.Id);
        using var clientA = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentA.Id);
        using var clientB = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentB.Id);

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        var baselineResponse = await human.PostAsJsonAsync($"{basePath}/baselines",
            new BaselineDraft("Hybrid plan", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "same policy" }, 1), Json);
        baselineResponse.EnsureSuccessStatusCode();
        var baselineId = (await baselineResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var campaignTargetId = await PinTargetAsync(human, tenant.Id, project.Id, $"acme/hybrid-{Guid.NewGuid():N}");

        var campaignResponse = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, [campaignTargetId], "Mixed campaign", "Mediated", $"camp-{Guid.NewGuid():N}"), Json);
        campaignResponse.EnsureSuccessStatusCode();
        var campaignId = (await campaignResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var activate = await human.PostAsJsonAsync($"{basePath}/campaigns/{campaignId}/transition",
            new TransitionCommand("Active", "start", 1, $"activate-{Guid.NewGuid():N}"), Json);
        activate.EnsureSuccessStatusCode();

        var runtimeAResponse = await clientA.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentA.Id, "laptop", "1.0", new[] { "code.write" }, "attest-a", "CustomerManaged", "customer"), Json);
        runtimeAResponse.EnsureSuccessStatusCode();
        var runtimeA = (await runtimeAResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var runtimeBResponse = await clientB.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentB.Id, "recorded-runner", "1.0", new[] { "code.write" }, "attest-b", "DevWeaveManaged", "devweave", null, "managed.compute"), Json);
        runtimeBResponse.EnsureSuccessStatusCode();
        var runtimeB = (await runtimeBResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        async Task<Guid> AcceptOffer(Guid runtimeId)
        {
            var offerResponse = await human.PostAsJsonAsync($"{basePath}/offers",
                new OfferDraft(campaignId, runtimeId, new[] { "code.write" }, DateTimeOffset.UtcNow.AddHours(1)), Json);
            offerResponse.EnsureSuccessStatusCode();
            var offerId = (await offerResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
            var decision = await human.PostAsJsonAsync($"{basePath}/offers/{offerId}/decide", new { accept = true }, Json);
            decision.EnsureSuccessStatusCode();
            var body = await decision.Content.ReadAsStringAsync();
            Assert.Contains("Accepted", body, StringComparison.Ordinal);
            return offerId;
        }

        await AcceptOffer(runtimeA);
        await AcceptOffer(runtimeB);

        var packageAResponse = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "External slice", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>(),
                ExecutionLocation: "CustomerManaged", Provider: "customer"), Json);
        var packageBResponse = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "Recorded managed slice", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>(),
                ExecutionLocation: "DevWeaveManaged", Provider: "devweave"), Json);
        packageAResponse.EnsureSuccessStatusCode();
        packageBResponse.EnsureSuccessStatusCode();
        var packageA = (await packageAResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var packageB = (await packageBResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var listed = await human.GetStringAsync($"{basePath}/campaigns/{campaignId}/packages");
        Assert.Contains(baselineId.ToString(), listed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CustomerManaged", listed, StringComparison.Ordinal);
        Assert.Contains("DevWeaveManaged", listed, StringComparison.Ordinal);

        var targetResponse = await human.PostAsJsonAsync($"{basePath}/codebase-targets",
            new CodebaseTargetDraft("github", "acme/hybrid", "main", "abc1234"), Json);
        targetResponse.EnsureSuccessStatusCode();
        var targetId = (await targetResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        async Task<Guid> QueueReference(HttpClient client, Guid packageId, Guid runtimeId, string key)
        {
            var leaseResponse = await client.PostAsJsonAsync($"{basePath}/leases",
                new LeaseRequest(packageId, runtimeId, $"paths:/{key}", DateTimeOffset.UtcNow.AddHours(1), 0, $"lease-{key}"), Json);
            leaseResponse.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Remove("X-Runtime-Id");
            client.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeId.ToString());
            var changeResponse = await client.PostAsJsonAsync($"{basePath}/change-sets",
                new ChangeSetDraft(packageId, targetId, $"github:pr/{key}", "def5678", new[] { $"{key}/Program.cs" }), Json);
            changeResponse.EnsureSuccessStatusCode();
            var changeSetId = (await changeResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
            var queueResponse = await human.PostAsJsonAsync($"{basePath}/integration-queue",
                new QueueDraft(changeSetId, $"queue-{key}"), Json);
            queueResponse.EnsureSuccessStatusCode();
            var queueId = (await queueResponse.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
            var stage = await human.PostAsJsonAsync($"{basePath}/integration-queue/{queueId}/stage",
                new { stage = "Reviewed", note = "Same integration policy. DevWeave did not merge." }, Json);
            stage.EnsureSuccessStatusCode();
            return queueId;
        }

        await QueueReference(clientA, packageA, runtimeA, "external");
        await QueueReference(clientB, packageB, runtimeB, "managed");

        var knowledge = await human.GetStringAsync($"/tenants/{tenant.Id}/projects/{project.Id}/knowledge");
        Assert.DoesNotContain("def5678", knowledge, StringComparison.Ordinal);
        Assert.DoesNotContain("managed.compute", knowledge, StringComparison.Ordinal);
    }

    [Fact]
    public async Task COM_023_one_project_cannot_consume_the_other_projects_campaign_slot()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var tenant = await CreateTenantAsync($"Fair {suffix}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{suffix}@example.test");
        using var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        using var platform = _factory.CreatePlatformAdminClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"f{suffix}"[..12], "Fair", "1");
        var projectA = await CreateProjectAsync(tenant.Id, $"a{suffix}"[..12], profile.Id, owner.Id);
        var projectB = await CreateProjectAsync(tenant.Id, $"b{suffix}"[..12], profile.Id, owner.Id);

        var published = await platform.PostAsJsonAsync($"/tenants/{tenant.Id}/commercial/plans", new PlanDraft(
            $"fair-{suffix}",
            "1.0",
            DateTimeOffset.UtcNow,
            [
                new EntitlementRule("campaigns.concurrent", 2, "count", "Block"),
                new EntitlementRule("campaigns.concurrent.project", 1, "count", "Block"),
            ]), Json);
        published.EnsureSuccessStatusCode();
        var planId = (await published.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var assigned = await platform.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/commercial/assignments",
            new { planId, effectiveAt = DateTimeOffset.UtcNow }, Json);
        assigned.EnsureSuccessStatusCode();

        await SeedApprovedPlanAsync(tenant.Id, projectA.Id, owner.Id);
        await SeedApprovedPlanAsync(tenant.Id, projectB.Id, owner.Id);
        var baselineA = await LockBaselineAsync(human, tenant.Id, projectA.Id, "Project A plan");
        var baselineB = await LockBaselineAsync(human, tenant.Id, projectB.Id, "Project B plan");
        var pinA = await PinTargetAsync(human, tenant.Id, projectA.Id, $"acme/a-{suffix}");
        var pinB = await PinTargetAsync(human, tenant.Id, projectB.Id, $"acme/b-{suffix}");

        var first = await human.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{projectA.Id}/coordination/campaigns",
            new CampaignDraft(baselineA, [pinA], "A first", "Mediated", $"a1-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await human.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{projectA.Id}/coordination/campaigns",
            new CampaignDraft(baselineA, [pinA], "A second", "Mediated", $"a2-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("campaigns.concurrent.project", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var other = await human.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{projectB.Id}/coordination/campaigns",
            new CampaignDraft(baselineB, [pinB], "B first", "Mediated", $"b1-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);

        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(5).ToString("O"));
        var decisionsResponse = await human.GetAsync($"/tenants/{tenant.Id}/commercial/decisions?from={from}&to={to}");
        decisionsResponse.EnsureSuccessStatusCode();
        var decisions = await decisionsResponse.Content.ReadAsStringAsync();
        Assert.Contains("campaigns.concurrent.project", decisions, StringComparison.Ordinal);
        Assert.Contains("Blocked", decisions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task COM_022_a_runtime_records_adapter_facts_without_changing_the_campaign()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var tenant = await CreateTenantAsync($"Adapter {suffix}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{suffix}@example.test");
        using var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"r{suffix}"[..12], "Adapter", "1");
        var project = await CreateProjectAsync(tenant.Id, $"r{suffix}"[..12], profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";
        var agentA = await CreateAgentAsync(tenant.Id, $"a-{suffix}@example.test");
        var agentB = await CreateAgentAsync(tenant.Id, $"b-{suffix}@example.test");
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentA.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentB.Id, owner.Id);
        using var clientA = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentA.Id);
        using var clientB = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentB.Id);

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        var baselineId = await LockBaselineAsync(human, tenant.Id, project.Id, "Adapter plan");
        var pinned = await PinTargetAsync(human, tenant.Id, project.Id, $"acme/adapter-{suffix}");
        var campaign = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, [pinned], "Shared campaign", "Mediated", $"camp-{suffix}"), Json);
        campaign.EnsureSuccessStatusCode();

        var registeredA = await clientA.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentA.Id, "laptop", "1.0", new[] { "code.write" }, $"attest-a-{suffix}",
                "CustomerManaged", "customer", "github"), Json);
        registeredA.EnsureSuccessStatusCode();
        var registeredB = await clientB.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentB.Id, "recorded-runner", "1.0", new[] { "code.review" }, $"attest-b-{suffix}",
                "DevWeaveManaged", "devweave", "customer-disk", "managed.compute"), Json);
        registeredB.EnsureSuccessStatusCode();

        var runtimes = await human.GetStringAsync($"{basePath}/runtimes");
        Assert.Contains("code.write", runtimes, StringComparison.Ordinal);
        Assert.Contains("code.review", runtimes, StringComparison.Ordinal);
        Assert.Contains("github", runtimes, StringComparison.Ordinal);
        Assert.Contains("customer-disk", runtimes, StringComparison.Ordinal);
        Assert.Contains("managed.compute", runtimes, StringComparison.Ordinal);
        Assert.Contains("CustomerManaged", runtimes, StringComparison.Ordinal);
        Assert.Contains("DevWeaveManaged", runtimes, StringComparison.Ordinal);

        var campaigns = await human.GetStringAsync($"{basePath}/campaigns");
        Assert.Contains("Shared campaign", campaigns, StringComparison.Ordinal);
        Assert.DoesNotContain("code.write", campaigns, StringComparison.Ordinal);
        Assert.DoesNotContain("code.review", campaigns, StringComparison.Ordinal);
        Assert.DoesNotContain("customer-disk", campaigns, StringComparison.Ordinal);
        Assert.DoesNotContain("managed.compute", campaigns, StringComparison.Ordinal);
    }

    [Fact]
    public async Task R1C_disconnect_frees_the_lease_and_keeps_the_workspace_reference()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var tenant = await CreateTenantAsync($"R1C {suffix}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{suffix}@example.test");
        using var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"c{suffix}"[..12], "R1C", "1");
        var project = await CreateProjectAsync(tenant.Id, $"c{suffix}"[..12], profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";
        var agentA = await CreateAgentAsync(tenant.Id, $"a-{suffix}@example.test");
        var agentB = await CreateAgentAsync(tenant.Id, $"b-{suffix}@example.test");
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentA.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentB.Id, owner.Id);
        using var clientA = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentA.Id);
        using var clientB = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentB.Id);

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        var baselineId = await LockBaselineAsync(human, tenant.Id, project.Id, "Shared goal");
        var targetId = await PinTargetAsync(human, tenant.Id, project.Id, $"acme/r1c-{suffix}");
        var campaignId = await CreateCampaignAsync(human, basePath, baselineId, targetId, $"Lease isolation {suffix}");
        var runtimeA = await RegisterRuntimeAsync(clientA, basePath, agentA.Id, "laptop-a", new[] { "code.write" });
        var runtimeB = await RegisterRuntimeAsync(clientB, basePath, agentB.Id, "laptop-b", new[] { "code.write" });

        var packagePayments = await PostIdAsync(human, $"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "Payments", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>()));
        var packageUi = await PostIdAsync(human, $"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "Checkout UI", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>()));

        var held = await clientA.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packagePayments, runtimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, $"lease-a-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, held.StatusCode);
        var leaseA = (await held.Content.ReadFromJsonAsync<LeaseView>(Json))!;
        var otherScope = await clientB.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packageUi, runtimeB, "paths:/ui", DateTimeOffset.UtcNow.AddHours(1), 0, $"lease-b-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, otherScope.StatusCode);
        var leaseB = (await otherScope.Content.ReadFromJsonAsync<LeaseView>(Json))!;

        var workspace = await human.PostAsJsonAsync($"{basePath}/workspace-refs", new WorkspaceDraft(packagePayments, "abc1234"), Json);
        Assert.Equal(HttpStatusCode.OK, workspace.StatusCode);
        var workspaceRef = await workspace.Content.ReadAsStringAsync();

        var revoke = await human.PostAsync($"{basePath}/runtimes/{runtimeA}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        var workspaceAfter = await human.PostAsJsonAsync($"{basePath}/workspace-refs", new WorkspaceDraft(packagePayments, "abc1234"), Json);
        Assert.Equal(HttpStatusCode.OK, workspaceAfter.StatusCode);
        Assert.Equal(workspaceRef, await workspaceAfter.Content.ReadAsStringAsync());
        Assert.Contains($"work/{packagePayments:N}", workspaceRef, StringComparison.Ordinal);
        Assert.DoesNotContain("class ", workspaceRef, StringComparison.Ordinal);

        clientA.DefaultRequestHeaders.Remove("X-Runtime-Id");
        clientA.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeA.ToString());
        var stale = await clientA.PostAsJsonAsync($"{basePath}/leases/{leaseA.Id}/renew",
            new { expectedFence = leaseA.Fence, expiresAt = DateTimeOffset.UtcNow.AddHours(2) }, Json);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var again = await clientA.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packagePayments, runtimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, $"lease-a-again-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        clientB.DefaultRequestHeaders.Remove("X-Runtime-Id");
        clientB.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeB.ToString());
        var stillHeld = await clientB.PostAsJsonAsync($"{basePath}/leases/{leaseB.Id}/renew",
            new { expectedFence = leaseB.Fence, expiresAt = DateTimeOffset.UtcNow.AddHours(2) }, Json);
        Assert.Equal(HttpStatusCode.OK, stillHeld.StatusCode);
        var taken = await clientB.PostAsJsonAsync($"{basePath}/leases",
            new LeaseRequest(packagePayments, runtimeB, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, $"lease-b-payments-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
        var reassigned = (await taken.Content.ReadFromJsonAsync<LeaseView>(Json))!;
        Assert.NotEqual(leaseA.Fence, reassigned.Fence);
        Assert.Equal(runtimeB, reassigned.RuntimeId);
    }

    [Fact]
    public async Task An_agent_registers_a_runtime_only_in_its_own_name()
    {
        using var two = await ArrangeTwoAgentsAsync();

        var impostor = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/runtimes",
            new RuntimeRegistration(two.AgentA, "laptop-b", "1.0", new[] { "code.write" }, $"attest-impostor-{Guid.NewGuid():N}"), Json);
        await AssertRefusedAsync(impostor, "its own name");
        Assert.Equal(2, (await ListRuntimesAsync(two)).Length);

        // Leaving the id out registers the runtime to the caller, as register_runtime does over MCP.
        var unnamed = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/runtimes",
            new RuntimeRegistration(Guid.Empty, "laptop-b2", "1.0", new[] { "code.write" }, $"attest-b2-{Guid.NewGuid():N}"), Json);
        Assert.Equal(HttpStatusCode.Created, unnamed.StatusCode);
        var unnamedId = (await unnamed.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;

        var runtimes = await ListRuntimesAsync(two);
        Assert.Equal(two.AgentA, Assert.Single(runtimes, r => r.Id == two.RuntimeA).PrincipalId);
        Assert.Equal(two.AgentB, Assert.Single(runtimes, r => r.Id == two.RuntimeB).PrincipalId);
        Assert.Equal(two.AgentB, Assert.Single(runtimes, r => r.Id == unnamedId).PrincipalId);
    }

    [Fact]
    public async Task An_agent_cannot_take_a_lease_on_another_agents_runtime()
    {
        using var two = await ArrangeTwoAgentsAsync();

        var stolen = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/leases",
            new LeaseRequest(two.PackageId, two.RuntimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-stolen"), Json);
        await AssertRefusedAsync(stolen, "another agent");
        Assert.Empty(await ListLeasesAsync(two));

        var own = await two.ClientA.PostAsJsonAsync($"{two.BasePath}/leases",
            new LeaseRequest(two.PackageId, two.RuntimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-own"), Json);
        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        Assert.Equal(two.RuntimeA, Assert.Single(await ListLeasesAsync(two)).RuntimeId);
    }

    [Fact]
    public async Task An_agent_cannot_heartbeat_another_agents_runtime()
    {
        using var two = await ArrangeTwoAgentsAsync();
        var before = Assert.Single(await ListRuntimesAsync(two), r => r.Id == two.RuntimeA).LastHeartbeatAt;

        var foreign = await two.ClientB.PostAsync($"{two.BasePath}/runtimes/{two.RuntimeA}/heartbeat", null);
        await AssertRefusedAsync(foreign, "another agent");
        Assert.Equal(before, Assert.Single(await ListRuntimesAsync(two), r => r.Id == two.RuntimeA).LastHeartbeatAt);

        var own = await two.ClientA.PostAsync($"{two.BasePath}/runtimes/{two.RuntimeA}/heartbeat", null);
        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
    }

    [Fact]
    public async Task An_agent_cannot_revoke_another_agents_runtime_but_a_person_can()
    {
        using var two = await ArrangeTwoAgentsAsync();
        var held = await two.ClientA.PostAsJsonAsync($"{two.BasePath}/leases",
            new LeaseRequest(two.PackageId, two.RuntimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-held"), Json);
        Assert.Equal(HttpStatusCode.Created, held.StatusCode);

        var foreign = await two.ClientB.PostAsync($"{two.BasePath}/runtimes/{two.RuntimeA}/revoke", null);
        await AssertRefusedAsync(foreign, "another agent");
        Assert.Equal("Connected", Assert.Single(await ListRuntimesAsync(two), r => r.Id == two.RuntimeA).Status);
        Assert.Equal(two.RuntimeA, Assert.Single(await ListLeasesAsync(two)).RuntimeId);

        // An agent may still disconnect its own runtime.
        var own = await two.ClientB.PostAsync($"{two.BasePath}/runtimes/{two.RuntimeB}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
        Assert.Equal("Disconnected", Assert.Single(await ListRuntimesAsync(two), r => r.Id == two.RuntimeB).Status);

        // A person may revoke any runtime in the project, as Studio's Agents page does.
        var person = await two.Human.PostAsync($"{two.BasePath}/runtimes/{two.RuntimeA}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, person.StatusCode);
        Assert.Equal("Disconnected", Assert.Single(await ListRuntimesAsync(two), r => r.Id == two.RuntimeA).Status);
        Assert.Empty(await ListLeasesAsync(two));
    }

    [Fact]
    public async Task An_agent_cannot_renew_or_release_a_lease_through_another_agents_runtime()
    {
        using var two = await ArrangeTwoAgentsAsync();
        var held = await two.ClientA.PostAsJsonAsync($"{two.BasePath}/leases",
            new LeaseRequest(two.PackageId, two.RuntimeA, "paths:/payments", DateTimeOffset.UtcNow.AddHours(1), 0, "lease-held"), Json);
        Assert.Equal(HttpStatusCode.Created, held.StatusCode);
        var lease = (await held.Content.ReadFromJsonAsync<LeaseView>(Json))!;

        // Agent B names agent A's runtime, which does hold the lease.
        two.ClientB.DefaultRequestHeaders.Add("X-Runtime-Id", two.RuntimeA.ToString());
        var renew = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/leases/{lease.Id}/renew",
            new { expectedFence = lease.Fence, expiresAt = DateTimeOffset.UtcNow.AddHours(2) }, Json);
        await AssertRefusedAsync(renew, "another agent");
        var release = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/leases/{lease.Id}/release",
            new { expectedFence = lease.Fence }, Json);
        await AssertRefusedAsync(release, "another agent");

        var still = Assert.Single(await ListLeasesAsync(two));
        Assert.Equal(lease.Id, still.Id);
        Assert.True(still.ExpiresAt < lease.ExpiresAt.AddSeconds(1), "The refused renew must not extend the lease.");

        two.ClientA.DefaultRequestHeaders.Add("X-Runtime-Id", two.RuntimeA.ToString());
        var ownRenew = await two.ClientA.PostAsJsonAsync($"{two.BasePath}/leases/{lease.Id}/renew",
            new { expectedFence = lease.Fence, expiresAt = DateTimeOffset.UtcNow.AddHours(2) }, Json);
        Assert.Equal(HttpStatusCode.OK, ownRenew.StatusCode);
        var renewed = (await ownRenew.Content.ReadFromJsonAsync<LeaseView>(Json))!;
        var ownRelease = await two.ClientA.PostAsJsonAsync($"{two.BasePath}/leases/{lease.Id}/release",
            new { expectedFence = renewed.Fence }, Json);
        Assert.Equal(HttpStatusCode.NoContent, ownRelease.StatusCode);
        Assert.Empty(await ListLeasesAsync(two));
    }

    [Fact]
    public async Task An_agent_cannot_offer_or_send_a_message_as_another_agents_runtime()
    {
        using var two = await ArrangeTwoAgentsAsync();

        var foreignOffer = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/offers",
            new OfferDraft(two.CampaignId, two.RuntimeA, new[] { "code.write" }, DateTimeOffset.UtcNow.AddHours(1)), Json);
        await AssertRefusedAsync(foreignOffer, "another agent");
        var ownOffer = await two.ClientB.PostAsJsonAsync($"{two.BasePath}/offers",
            new OfferDraft(two.CampaignId, two.RuntimeB, new[] { "code.write" }, DateTimeOffset.UtcNow.AddHours(1)), Json);
        Assert.Equal(HttpStatusCode.Created, ownOffer.StatusCode);

        var channelId = await PostIdAsync(two.Human, $"{two.BasePath}/channels", new ChannelDraft("Campaign", two.CampaignId, null));
        MessageDraft Message(string key) => new(
            channelId, "Status", "1.0", "{\"note\":\"payments ready\"}", Array.Empty<ResourceRef>(), null, key);

        two.ClientB.DefaultRequestHeaders.Add("X-Runtime-Id", two.RuntimeA.ToString());
        var foreignSend = await two.ClientB.PostAsJsonAsync(
            $"{two.BasePath}/channels/{channelId}/messages", Message($"msg-foreign-{Guid.NewGuid():N}"), Json);
        await AssertRefusedAsync(foreignSend, "another agent");

        two.ClientB.DefaultRequestHeaders.Remove("X-Runtime-Id");
        two.ClientB.DefaultRequestHeaders.Add("X-Runtime-Id", two.RuntimeB.ToString());
        var ownSend = await two.ClientB.PostAsJsonAsync(
            $"{two.BasePath}/channels/{channelId}/messages", Message($"msg-own-{Guid.NewGuid():N}"), Json);
        Assert.Equal(HttpStatusCode.OK, ownSend.StatusCode);
    }

    private sealed record TwoAgents(
        string BasePath,
        HttpClient Human,
        Guid AgentA,
        Guid AgentB,
        HttpClient ClientA,
        HttpClient ClientB,
        Guid RuntimeA,
        Guid RuntimeB,
        Guid CampaignId,
        Guid PackageId) : IDisposable
    {
        public void Dispose()
        {
            Human.Dispose();
            ClientA.Dispose();
            ClientB.Dispose();
        }
    }

    /// <summary>Two agents in one project, each with its own connected runtime, and one open package.</summary>
    private async Task<TwoAgents> ArrangeTwoAgentsAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var tenant = await CreateTenantAsync($"Own {suffix}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{suffix}@example.test");
        var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"w{suffix}"[..12], "Own", "1");
        var project = await CreateProjectAsync(tenant.Id, $"w{suffix}"[..12], profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";
        var agentA = await CreateAgentAsync(tenant.Id, $"a-{suffix}@example.test");
        var agentB = await CreateAgentAsync(tenant.Id, $"b-{suffix}@example.test");
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentA.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentB.Id, owner.Id);
        var clientA = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentA.Id);
        var clientB = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentB.Id);

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        var baselineId = await LockBaselineAsync(human, tenant.Id, project.Id, "Own runtimes");
        var targetId = await PinTargetAsync(human, tenant.Id, project.Id, $"acme/own-{suffix}");
        var campaignId = await CreateCampaignAsync(human, basePath, baselineId, targetId, $"Own runtimes {suffix}");
        var runtimeA = await RegisterRuntimeAsync(clientA, basePath, agentA.Id, "laptop-a", new[] { "code.write" });
        var runtimeB = await RegisterRuntimeAsync(clientB, basePath, agentB.Id, "laptop-b", new[] { "code.write" });
        var packageId = await PostIdAsync(human, $"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "Payments", Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>()));

        return new TwoAgents(basePath, human, agentA.Id, agentB.Id, clientA, clientB, runtimeA, runtimeB, campaignId, packageId);
    }

    /// <summary>A refusal is HTTP 403 with a JSON <c>error</c>, never the bearer Forbid result (HTTP 500 here).</summary>
    private static async Task AssertRefusedAsync(HttpResponseMessage response, string reason)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains(reason, body.RootElement.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    private async Task<RuntimeRow[]> ListRuntimesAsync(TwoAgents two) =>
        (await two.Human.GetFromJsonAsync<RuntimeRow[]>($"{two.BasePath}/runtimes", Json))!;

    private async Task<LeaseRow[]> ListLeasesAsync(TwoAgents two) =>
        (await two.Human.GetFromJsonAsync<LeaseRow[]>($"{two.BasePath}/leases", Json))!;

    private sealed record RuntimeRow(Guid Id, Guid PrincipalId, string Status, DateTimeOffset? LastHeartbeatAt);

    private sealed record LeaseRow(Guid Id, Guid RuntimeId, DateTimeOffset ExpiresAt);

    private async Task<Guid> PostIdAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    [Fact]
    public async Task R1B_two_runtimes_are_assigned_coherent_packages_on_one_baseline()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var tenant = await CreateTenantAsync($"R1B {suffix}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{suffix}@example.test");
        using var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"b{suffix}"[..12], "R1B", "1");
        var project = await CreateProjectAsync(tenant.Id, $"b{suffix}"[..12], profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";
        var agentA = await CreateAgentAsync(tenant.Id, $"a-{suffix}@example.test");
        var agentB = await CreateAgentAsync(tenant.Id, $"b-{suffix}@example.test");
        var agentC = await CreateAgentAsync(tenant.Id, $"c-{suffix}@example.test");
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentA.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentB.Id, owner.Id);
        await GrantProjectAccessAsync(tenant.Id, project.Id, agentC.Id, owner.Id);
        using var clientA = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentA.Id);
        using var clientB = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentB.Id);
        using var clientC = _factory.CreateAuthenticatedAgentClient(tenant.Id, agentC.Id);

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        Guid revisionId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            revisionId = await db.KnowledgeRevisions.AsNoTracking()
                .Where(revision => revision.TenantId == new TenantId(tenant.Id))
                .Select(revision => revision.Id.Value)
                .SingleAsync();
        }

        var baselineId = await LockBaselineAsync(human, tenant.Id, project.Id, "Shared goal");
        var targetId = await PinTargetAsync(human, tenant.Id, project.Id, $"acme/r1b-{suffix}");
        var campaignId = await CreateCampaignAsync(human, basePath, baselineId, targetId, $"One baseline {suffix}");
        var otherCampaignId = await CreateCampaignAsync(human, basePath, baselineId, targetId, $"Other campaign {suffix}");

        var runtimeA = await RegisterRuntimeAsync(clientA, basePath, agentA.Id, "laptop-a", new[] { "code.write" });
        var runtimeB = await RegisterRuntimeAsync(clientB, basePath, agentB.Id, "laptop-b", new[] { "code.review" });
        var runtimeC = await RegisterRuntimeAsync(clientC, basePath, agentC.Id, "laptop-c", Array.Empty<string>());

        var packageA = await CreatePackageAsync(human, basePath, campaignId, baselineId, "Payments", Array.Empty<Guid>(), revisionId);
        var missing = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, "Missing edge", new[] { Guid.NewGuid() }, Array.Empty<string>(), Array.Empty<string>(), new[] { revisionId }), Json);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var packageB = await CreatePackageAsync(human, basePath, campaignId, baselineId, "Checkout", new[] { packageA }, revisionId);
        var foreign = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(otherCampaignId, baselineId, "Cross campaign", new[] { packageA }, Array.Empty<string>(), Array.Empty<string>(), new[] { revisionId }), Json);
        Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);

        var early = await human.PostAsJsonAsync($"{basePath}/packages/{packageA}/assignments", new { runtimeId = runtimeA }, Json);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        await AcceptOfferAsync(human, basePath, campaignId, runtimeA, new[] { "code.write" });
        await AcceptOfferAsync(human, basePath, campaignId, runtimeB, new[] { "code.review" });
        await AcceptOfferAsync(human, basePath, campaignId, runtimeC, new[] { "code.write" });

        var unfit = await human.PostAsJsonAsync($"{basePath}/packages/{packageA}/assignments", new { runtimeId = runtimeC }, Json);
        Assert.Equal(HttpStatusCode.Conflict, unfit.StatusCode);

        var assignedA = await human.PostAsJsonAsync($"{basePath}/packages/{packageA}/assignments", new { runtimeId = runtimeA }, Json);
        var assignedB = await human.PostAsJsonAsync($"{basePath}/packages/{packageB}/assignments", new { runtimeId = runtimeB }, Json);
        Assert.Equal(HttpStatusCode.Created, assignedA.StatusCode);
        Assert.Equal(HttpStatusCode.Created, assignedB.StatusCode);
        var again = await human.PostAsJsonAsync($"{basePath}/packages/{packageA}/assignments", new { runtimeId = runtimeB }, Json);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var listed = await human.GetFromJsonAsync<PackageRow[]>($"{basePath}/campaigns/{campaignId}/packages", Json);
        Assert.NotNull(listed);
        Assert.Equal(2, listed.Length);
        Assert.All(listed, row => Assert.Equal(baselineId, row.BaselineId));
        var first = Assert.Single(listed, row => row.Id == packageA);
        var second = Assert.Single(listed, row => row.Id == packageB);
        Assert.Empty(first.DependsOnPackageIds);
        Assert.Equal(packageA, Assert.Single(second.DependsOnPackageIds));
        Assert.Equal(runtimeA, first.AssignedRuntimeId);
        Assert.Equal(runtimeB, second.AssignedRuntimeId);
        Assert.NotEqual(first.ContextSnapshotId, second.ContextSnapshotId);
        Assert.Equal(revisionId, Assert.Single(first.SnapshotRevisionIds));
        Assert.Equal(revisionId, Assert.Single(second.SnapshotRevisionIds));
    }

    private async Task<Guid> CreateCampaignAsync(HttpClient human, string basePath, Guid baselineId, Guid targetId, string objective)
    {
        var response = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, [targetId], objective, "Mediated", $"camp-{Guid.NewGuid():N}"), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    private async Task<Guid> RegisterRuntimeAsync(HttpClient client, string basePath, Guid agentId, string runtimeClass, IReadOnlyList<string> capabilities)
    {
        var response = await client.PostAsJsonAsync($"{basePath}/runtimes",
            new RuntimeRegistration(agentId, runtimeClass, "1.0", capabilities, $"attest-{runtimeClass}-{Guid.NewGuid():N}"), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    private async Task<Guid> CreatePackageAsync(
        HttpClient human, string basePath, Guid campaignId, Guid baselineId, string objective, IReadOnlyList<Guid> dependsOn, Guid revisionId)
    {
        var response = await human.PostAsJsonAsync($"{basePath}/packages",
            new PackageDraft(campaignId, baselineId, objective, dependsOn, Array.Empty<string>(), Array.Empty<string>(), new[] { revisionId }), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    private async Task AcceptOfferAsync(HttpClient human, string basePath, Guid campaignId, Guid runtimeId, IReadOnlyList<string> capabilities)
    {
        var offer = await human.PostAsJsonAsync($"{basePath}/offers",
            new OfferDraft(campaignId, runtimeId, capabilities, DateTimeOffset.UtcNow.AddHours(1)), Json);
        offer.EnsureSuccessStatusCode();
        var offerId = (await offer.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var decision = await human.PostAsJsonAsync($"{basePath}/offers/{offerId}/decide", new { accept = true }, Json);
        decision.EnsureSuccessStatusCode();
    }

    private sealed record PackageRow(
        Guid Id,
        Guid BaselineId,
        Guid[] DependsOnPackageIds,
        Guid? AssignedRuntimeId,
        Guid? ContextSnapshotId,
        Guid[] SnapshotRevisionIds);

    [Fact]
    public async Task R1A_a_campaign_stores_the_approved_baseline_and_the_pinned_commit()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var tenant = await CreateTenantAsync($"R1A {suffix}");
        var owner = await CreateOwnerAsync(tenant.Id, $"lead-{suffix}@example.test");
        using var human = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, $"p{suffix}"[..12], "R1A", "1");
        var project = await CreateProjectAsync(tenant.Id, $"p{suffix}"[..12], profile.Id, owner.Id);
        var other = await CreateProjectAsync(tenant.Id, $"o{suffix}"[..12], profile.Id, owner.Id);
        var basePath = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination";

        await SeedApprovedPlanAsync(tenant.Id, project.Id, owner.Id);
        var baselineId = await LockBaselineAsync(human, tenant.Id, project.Id, "Approved plan");
        var targetId = await PinTargetAsync(human, tenant.Id, project.Id, $"acme/r1a-{suffix}");
        var foreignId = await PinTargetAsync(human, tenant.Id, other.Id, $"acme/other-{suffix}");

        var missing = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, Array.Empty<Guid>(), "Unpinned", "Mediated", $"none-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("pinned codebase commit", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var foreign = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, [foreignId], "Foreign pin", "Mediated", $"foreign-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        var created = await human.PostAsJsonAsync($"{basePath}/campaigns",
            new CampaignDraft(baselineId, [targetId], "Pinned campaign", "Mediated", $"pin-{suffix}"), Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var listed = await human.GetStringAsync($"{basePath}/campaigns");
        Assert.Contains(baselineId.ToString(), listed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(targetId.ToString(), listed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("abc1234", listed, StringComparison.Ordinal);
        Assert.Contains($"acme/r1a-{suffix}", listed, StringComparison.Ordinal);
    }

    private async Task<Guid> PinTargetAsync(HttpClient human, Guid tenantId, Guid projectId, string repositoryId)
    {
        var response = await human.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/coordination/codebase-targets",
            new CodebaseTargetDraft("github", repositoryId, "main", "abc1234"), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    private async Task<Guid> LockBaselineAsync(HttpClient human, Guid tenantId, Guid projectId, string label)
    {
        var response = await human.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/coordination/baselines",
            new BaselineDraft(label, Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "same policy" }, 1), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    private sealed record IdResponse(Guid Id);

    private async Task SeedApprovedPlanAsync(Guid tenantId, Guid projectId, Guid actorId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var actor = new PrincipalId(actorId);
        var item = KnowledgeItem.Create(new TenantId(tenantId), new ProjectId(projectId), "plan-root",
            "Checkout plan", Classification.Internal, RepresentationKind.Text, "doc.note", "1.0", actor);
        var revision = item.AddRevision("1.0", "{\"summary\":\"Checkout\"}", actor, "Initial plan", null, null, 0);
        item.Approve(revision.Id);
        db.Add(item);
        db.Add(revision);
        db.Add(PlanOutlineNode.Create(item.TenantId, item.ProjectId, item.Id, item.Id, null, 0, actor));
        await db.SaveChangesAsync();
    }

    private async Task<TenantResponse> CreateTenantAsync(string name)
    {
        using var response = await _anon.PostAsJsonAsync("/tenants", new CreateTenantRequest(name), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TenantResponse>(Json))!;
    }

    private async Task<PrincipalResponse> CreateOwnerAsync(Guid tenantId, string email)
    {
        using var principalResponse = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals",
            new CreatePrincipalRequest(email, PrincipalType.Human), Json);
        principalResponse.EnsureSuccessStatusCode();
        var owner = (await principalResponse.Content.ReadFromJsonAsync<PrincipalResponse>(Json))!;

        using var invite = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/members",
            new InviteMemberRequest(owner.Id, MembershipRole.Owner), Json);
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<MembershipResponse>(Json))!;
        using var activate = await _anon.PostAsync($"/tenants/{tenantId}/members/{membership.Id}/activate", null);
        activate.EnsureSuccessStatusCode();
        return owner;
    }

    private async Task<PrincipalResponse> CreateAgentAsync(Guid tenantId, string email)
    {
        using var response = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals",
            new CreatePrincipalRequest(email, PrincipalType.AiAgent), Json);
        response.EnsureSuccessStatusCode();
        var agent = (await response.Content.ReadFromJsonAsync<PrincipalResponse>(Json))!;

        using var invite = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/members",
            new InviteMemberRequest(agent.Id, MembershipRole.Member), Json);
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<MembershipResponse>(Json))!;
        using var activate = await _anon.PostAsync($"/tenants/{tenantId}/members/{membership.Id}/activate", null);
        activate.EnsureSuccessStatusCode();
        return agent;
    }

    private async Task GrantProjectAccessAsync(Guid tenantId, Guid projectId, Guid principalId, Guid granterId)
    {
        var client = _factory.CreateAuthenticatedHumanClient(tenantId, granterId);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/members",
            new GrantProjectMembershipRequest(principalId, ProjectRole.Member), Json);
        response.EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var tenant = new TenantId(tenantId);
        var project = new ProjectId(projectId);
        var agent = new PrincipalId(principalId);
        var owner = new PrincipalId(granterId);
        foreach (var capability in new[]
                 {
                     AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge, AgentCapability.ExecuteWorkflow,
                 })
        {
            var grant = AgentGrant.Propose(tenant, project, agent, capability, null, Classification.Internal);
            grant.Approve(owner);
            db.Add(grant);
        }
        if (!await db.AgentCredentials.AnyAsync(c => c.TenantId == tenant && c.AgentId == agent))
            db.Add(AgentCredential.Issue(tenant, agent, "test", "hash", null));
        await db.SaveChangesAsync();
    }

    private async Task<LifecycleProfileResponse> CreateLifecycleProfileAsync(Guid tenantId, string key, string name, string version)
    {
        using var response = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/lifecycle-profiles",
            new CreateLifecycleProfileRequest(key, name, version), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LifecycleProfileResponse>(Json))!;
    }

    private async Task<ProjectResponse> CreateProjectAsync(Guid tenantId, string key, Guid lifecycleProfileId, Guid createdBy)
    {
        var client = _factory.CreateAuthenticatedHumanClient(tenantId, createdBy);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects",
            new CreateProjectRequest("Shared Repo", key, null, lifecycleProfileId, createdBy), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectResponse>(Json))!;
    }
}
