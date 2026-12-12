using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevWeave.Application.Projects;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Planning;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Case playbook gaps from docs/agent-guide.md. Each part is one fact and is run before the next part
/// is added. Already covered elsewhere: C2 specifications, C3 plan import, C4 expansion and Work claims,
/// C8 reported Completed staying unverified.
/// </summary>
public sealed class McpCasePlaybookTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;

    public McpCasePlaybookTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
    }

    [Fact]
    public async Task Part1_handshake_lists_cases_and_hides_human_gates()
    {
        var seed = await SeedAsync();
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        var init = await CallAsync(executor, url, 1, McpMethods.Initialize, null);
        var instructions = McpJson.Result(init).GetProperty("instructions").GetString();
        Assert.NotNull(instructions);
        Assert.Contains("Pick one case", instructions, StringComparison.Ordinal);
        Assert.Contains("C0 connect", instructions, StringComparison.Ordinal);
        Assert.Contains("C1 brainstorm", instructions, StringComparison.Ordinal);
        Assert.Contains("C2 specifications", instructions, StringComparison.Ordinal);
        // An agent looks at what DevWeave already offers before it makes up topics of its own.
        Assert.Contains(McpServer.CatalogFirst, instructions, StringComparison.Ordinal);
        Assert.Contains("C3 empty plan", instructions, StringComparison.Ordinal);
        Assert.Contains("C3 existing build", instructions, StringComparison.Ordinal);
        Assert.Contains("work.completion_estimate", instructions, StringComparison.Ordinal);
        Assert.Contains("there is no Done", instructions, StringComparison.Ordinal);
        Assert.Contains("one outline root", instructions, StringComparison.Ordinal);
        Assert.Contains("previous revision", instructions, StringComparison.Ordinal);
        Assert.Contains("stale version is -32009", instructions, StringComparison.Ordinal);
        Assert.Contains("C4 later design", instructions, StringComparison.Ordinal);
        Assert.Contains("C5 plan moved", instructions, StringComparison.Ordinal);
        Assert.Contains("C6 code", instructions, StringComparison.Ordinal);
        // Only the holder of the lease records commits, so the playbook has to say it before the lease is let go.
        Assert.Contains("submit_change_set your commit while you still hold the lease", instructions, StringComparison.Ordinal);
        Assert.Contains("C9 handoff — submit_change_set if there is a new commit, release_lease", instructions, StringComparison.Ordinal);
        Assert.Contains("C7 test", instructions, StringComparison.Ordinal);
        Assert.Contains("C8 quality", instructions, StringComparison.Ordinal);
        Assert.Contains("C9 handoff", instructions, StringComparison.Ordinal);
        Assert.Contains("C10 integrate", instructions, StringComparison.Ordinal);
        Assert.Contains("C11 production", instructions, StringComparison.Ordinal);
        Assert.Contains("C12 refused", instructions, StringComparison.Ordinal);
        Assert.Contains("there is no deploy tool", instructions, StringComparison.Ordinal);
        Assert.Contains("you cannot verify or approve", instructions, StringComparison.Ordinal);
        // How to report is said in the same words wherever an agent reads about it.
        Assert.Contains(McpServer.Reporting, instructions, StringComparison.Ordinal);
        var tools = (await CallAsync(executor, url, 5, McpMethods.ListTools, new { })).GetProperty("result").GetProperty("tools").EnumerateArray()
            .ToDictionary(tool => tool.GetProperty("name").GetString()!, tool => tool.GetProperty("description").GetString()!);
        foreach (var name in new[] { "report_work_item", "report_workthrough" })
            Assert.Contains(McpServer.Reporting, tools[name], StringComparison.Ordinal);
        // The tools an agent reaches for say the same: look in the built-in catalog, and extend it only when nothing fits.
        var plannerTools = (await CallAsync(planner, url, 6, McpMethods.ListTools, new { })).GetProperty("result").GetProperty("tools").EnumerateArray()
            .ToDictionary(tool => tool.GetProperty("name").GetString()!, tool => tool.GetProperty("description").GetString()!);
        Assert.Contains("Prefer a profile of the built-in catalog", plannerTools["propose_spec_profile"], StringComparison.Ordinal);
        Assert.Contains("Only when nothing in the built-in catalog fits", plannerTools["propose_spec_overlay"], StringComparison.Ordinal);
        Assert.Contains("Look here before proposing anything", plannerTools["get_spec_catalog"], StringComparison.Ordinal);
        // The design agent writes the criteria before the work (ADR-005), and hears it wherever it proposes work.
        var plannerInit = await CallAsync(planner, url, 7, McpMethods.Initialize, null);
        Assert.Contains(McpServer.CriteriaFirst, McpJson.Result(plannerInit).GetProperty("instructions").GetString(), StringComparison.Ordinal);
        foreach (var name in new[] { "propose_initial_plan", "propose_plan_expansion" })
            Assert.Contains(McpServer.CriteriaFirst, plannerTools[name], StringComparison.Ordinal);

        var executionTools = await ToolNamesAsync(executor, url, 2);
        Assert.Contains("request_assignment", executionTools);
        Assert.Contains("report_workthrough", executionTools);
        Assert.Contains("release_lease", executionTools);
        Assert.DoesNotContain("propose_initial_plan", executionTools);
        Assert.DoesNotContain("verify_work_item", executionTools);
        Assert.DoesNotContain("approve_work_item", executionTools);
        Assert.DoesNotContain(executionTools, name => name.Contains("deploy", StringComparison.OrdinalIgnoreCase));

        var planningTools = await ToolNamesAsync(planner, url, 3);
        Assert.Contains("propose_initial_plan", planningTools);
        Assert.Contains("report_work_item", planningTools);
        Assert.DoesNotContain("request_assignment", planningTools);
        Assert.DoesNotContain("submit_change_set", planningTools);
        Assert.DoesNotContain(planningTools, name => name.Contains("deploy", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("get_project_metrics", planningTools);
    }

    [Fact]
    public async Task Planner_reads_closed_loop_metrics()
    {
        var seed = await SeedAsync();
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        var payload = McpJson.Payload(await CallAsync(planner, url, 1, McpMethods.CallTool, new
        {
            name = "get_project_metrics",
            arguments = new { },
        }));
        var metrics = payload.GetProperty("metrics").EnumerateArray().ToList();
        Assert.Contains(metrics, metric => metric.GetProperty("key").GetString() == "closedloop.traceability_coverage");
        Assert.Contains(metrics, metric => metric.GetProperty("key").GetString() == "closedloop.freshness");
        Assert.Contains(metrics, metric => metric.GetProperty("key").GetString() == "closedloop.actionability");
        var coverage = Assert.Single(metrics, metric =>
            metric.GetProperty("key").GetString() == "closedloop.requirement_verification_coverage");
        Assert.Equal(ClosedLoopAnalytics.DefinitionVersion, coverage.GetProperty("definitionVersion").GetString());
    }

    [Fact]
    public async Task Metrics_are_refused_without_ReadKnowledge()
    {
        var seed = await SeedAsync();
        PrincipalId courierId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var courier = Principal.Create(seed.Tenant.Id, $"courier-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
            db.Add(courier);
            db.Add(ProjectMembership.Grant(seed.Tenant.Id, seed.Project.Id, courier.Id, ProjectRole.Member));
            db.Add(AgentCredential.Issue(seed.Tenant.Id, courier.Id, "test", "hashed-courier", null));
            db.Add(Approved(seed.Tenant.Id, seed.Project.Id, courier.Id, seed.Owner.Id, AgentCapability.ExecuteWorkflow));
            await db.SaveChangesAsync();
            courierId = courier.Id;
        }

        using var courierClient = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, courierId.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var tools = await ToolNamesAsync(courierClient, url, 1);
        Assert.DoesNotContain("get_project_metrics", tools);

        var refused = await CallAsync(courierClient, url, 2, McpMethods.CallTool, new
        {
            name = "get_project_metrics",
            arguments = new { },
        });
        var error = refused.GetProperty("error");
        Assert.Equal(-32003, error.GetProperty("code").GetInt32());
        Assert.Equal("forbidden", error.GetProperty("data").GetProperty("kind").GetString());

        // The refusal says what is missing and what the agent does hold, so it can tell an owner exactly what to fix.
        var data = error.GetProperty("data");
        Assert.Equal("not-granted", data.GetProperty("reason").GetString());
        Assert.Contains("ReadKnowledge", data.GetProperty("requiredCapabilities").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(new[] { "ExecuteWorkflow" }, data.GetProperty("activeCapabilities").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Contains("Owner or Admin", data.GetProperty("hint").GetString(), StringComparison.Ordinal);
        Assert.Contains("ReadKnowledge", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refusal_tells_a_proposed_revoked_or_expired_grant_apart_from_a_missing_one()
    {
        var seed = await SeedAsync();
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        var agents = new Dictionary<string, PrincipalId>();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            foreach (var reason in new[] { "pending-approval", "revoked", "expired" })
            {
                var agent = Principal.Create(seed.Tenant.Id, $"{reason}-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
                db.Add(agent);
                db.Add(ProjectMembership.Grant(seed.Tenant.Id, seed.Project.Id, agent.Id, ProjectRole.Member));
                db.Add(AgentCredential.Issue(seed.Tenant.Id, agent.Id, "test", $"hashed-{reason}", null));

                var grant = AgentGrant.Propose(
                    seed.Tenant.Id, seed.Project.Id, agent.Id, AgentCapability.ReadKnowledge,
                    reason == "expired" ? past : null, Classification.Internal);
                if (reason != "pending-approval")
                    grant.Approve(seed.Owner.Id);
                if (reason == "revoked")
                    grant.Revoke(seed.Owner.Id);
                db.Add(grant);
                agents[reason] = agent.Id;
            }

            await db.SaveChangesAsync();
        }

        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var id = 1;
        foreach (var (reason, agentId) in agents)
        {
            using var client = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, agentId.Value);
            var refused = await CallAsync(client, url, id++, McpMethods.CallTool, new { name = "get_project_metrics", arguments = new { } });
            var error = refused.GetProperty("error");
            Assert.Equal(-32003, error.GetProperty("code").GetInt32());
            Assert.Equal(reason, error.GetProperty("data").GetProperty("reason").GetString());
            Assert.Empty(error.GetProperty("data").GetProperty("activeCapabilities").EnumerateArray());
        }
    }

    [Fact]
    public async Task Part2_two_devices_keep_disjoint_leases_and_hand_off()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "lock", "part2");
        Guid baselineId, campaignId, targetId;
        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", [], [], ["criterion"], 1));
            targetId = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [targetId], "Build", "Mediated", "camp-part2"));
        }

        using var deviceA = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var deviceB = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var id = 0;

        async Task<JsonElement> Tool(HttpClient client, string name, object arguments) =>
            await CallAsync(client, url, ++id, McpMethods.CallTool, new { name, arguments });

        static void Refused(JsonElement reply, int code, string kind)
        {
            var error = reply.GetProperty("error");
            Assert.Equal(code, error.GetProperty("code").GetInt32());
            Assert.Equal(kind, error.GetProperty("data").GetProperty("kind").GetString());
        }

        var targets = McpJson.Payload(await Tool(deviceA, "list_codebase_targets", new { }))
            .GetProperty("codebaseTargets");
        Assert.Contains(targets.EnumerateArray(), target =>
            target.GetProperty("id").GetGuid() == targetId &&
            target.GetProperty("repositoryId").GetString() == "acme/app");

        var runtimeA = McpJson.Payload(await Tool(deviceA, "register_runtime", new
        {
            runtimeClass = "laptop-a", protocolVersion = McpServer.ProtocolVersion,
            capabilities = new[] { "code.write" }, attestationRef = $"attest-a-{Guid.NewGuid():N}",
        })).GetProperty("id").GetGuid();
        deviceA.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeA.ToString());
        var runtimeB = McpJson.Payload(await Tool(deviceB, "register_runtime", new
        {
            runtimeClass = "laptop-b", protocolVersion = McpServer.ProtocolVersion,
            capabilities = new[] { "code.write" }, attestationRef = $"attest-b-{Guid.NewGuid():N}",
        })).GetProperty("id").GetGuid();
        deviceB.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeB.ToString());

        var packageId = McpJson.Payload(await Tool(deviceA, "create_work_package", new
        {
            campaignId, baselineId, objective = "Shared codebase",
            implementsRevisionIds = new[] { seed.RootRevision.Id.Value },
        })).GetProperty("id").GetGuid();

        var leaseA = McpJson.Payload(await Tool(deviceA, "request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/payments",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(20).ToString("O"), idempotencyKey = "lease-a",
        }));
        var leaseAId = leaseA.GetProperty("id").GetGuid();
        var fenceA = leaseA.GetProperty("fence").GetInt64();

        Refused(await Tool(deviceB, "request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/payments",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(20).ToString("O"), idempotencyKey = "lease-conflict",
        }), -32009, "conflict");

        var leaseB = McpJson.Payload(await Tool(deviceB, "request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/ui",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(20).ToString("O"), idempotencyKey = "lease-b",
        }));
        Assert.NotEqual(leaseAId, leaseB.GetProperty("id").GetGuid());

        Refused(await Tool(deviceB, "heartbeat_lease", new
        {
            leaseId = leaseAId, expectedFence = fenceA,
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(30).ToString("O"),
        }), -32003, "forbidden");
        Refused(await Tool(deviceB, "release_lease", new { leaseId = leaseAId, expectedFence = fenceA }),
            -32003, "forbidden");

        var channelId = McpJson.Payload(await Tool(deviceA, "open_channel", new
        {
            channelType = "Campaign", campaignId,
        })).GetProperty("id").GetGuid();
        McpJson.Payload(await Tool(deviceA, "send_project_message", new
        {
            channelId, messageType = "Handoff",
            payload = new { sha = "def5678", paths = new[] { "src/Payments" }, remaining = "finish refunds" },
            idempotencyKey = "handoff-1",
        }));
        var replay = McpJson.Payload(await Tool(deviceB, "read_messages_after_cursor", new
        {
            channelId, afterSequence = 0, limit = 10,
        })).GetProperty("messages").ToString();
        Assert.Contains("def5678", replay, StringComparison.Ordinal);
        Assert.Contains("finish refunds", replay, StringComparison.Ordinal);

        Assert.True(McpJson.Payload(await Tool(deviceA, "release_lease", new
        {
            leaseId = leaseAId, expectedFence = fenceA,
        })).GetProperty("released").GetBoolean());

        var taken = McpJson.Payload(await Tool(deviceB, "request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/payments",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(20).ToString("O"), idempotencyKey = "lease-handoff",
        }));
        Assert.NotEqual(leaseAId, taken.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Part3_plan_change_allows_blocked_report_and_refuses_further_work()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "lock", "part3");
        Guid baselineId, campaignId, packageId, leaseId, runtimeId;
        long fence;
        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", [], [], ["criterion"], 1));
            var pinned = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [pinned], "Build", "Mediated", "camp-part3"));
            runtimeId = await services.GetRequiredService<IRuntimeRegistry>().RegisterAsync(owner,
                new RuntimeRegistration(seed.Executor.Id.Value, "laptop", "1.0", ["code.write"], $"attest-{Guid.NewGuid():N}"));
            packageId = await services.GetRequiredService<IParticipationScheduler>().CreatePackageAsync(owner,
                new PackageDraft(campaignId, baselineId, "Implement", [], [], [], [seed.RootRevision.Id.Value]));
            var lease = await services.GetRequiredService<ILeaseAuthority>().AcquireAsync(owner,
                new LeaseRequest(packageId, runtimeId, "paths:/api", DateTimeOffset.UtcNow.AddMinutes(20), 0, "lease-part3"));
            leaseId = lease.Id;
            fence = lease.Fence;
        }

        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        agent.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeId.ToString());
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var id = 0;
        Task<JsonElement> Tool(string name, object arguments) =>
            CallAsync(agent, url, ++id, McpMethods.CallTool, new { name, arguments });

        using (var change = _factory.Services.CreateScope())
        {
            var db = change.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var root = await db.KnowledgeItems.SingleAsync(item => item.Id == seed.RootRevision.KnowledgeItemId);
            var next = root.AddRevision("1.0", "{\"summary\":\"Changed\"}", seed.Owner.Id, "changed", null, null, root.CurrentRevisionNumber);
            db.Add(next);
            await db.SaveChangesAsync();
            root.Approve(next.Id);
            await db.SaveChangesAsync();
            await change.ServiceProvider.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 2", [], [], ["criterion"], 2));
        }

        var status = McpJson.Payload(await Tool("get_work_status", new { workPackageId = packageId }));
        Assert.False(status.GetProperty("canProgress").GetBoolean());
        Assert.False(status.GetProperty("onCurrentPlan").GetBoolean());

        var blocked = McpJson.Payload(await Tool("report_workthrough", new
        {
            workPackageId = packageId, kind = "Blocked", outcome = "Stopped for the new baseline",
            blockedReason = "Campaign suspended",
        }));
        Assert.Equal("Blocked", blocked.GetProperty("kind").GetString());

        var succeeded = await Tool("report_workthrough", new
        {
            workPackageId = packageId, kind = "Succeeded", outcome = "Claimed done after the plan moved",
            whatSucceeded = "Nothing",
        });
        Assert.Equal(-32009, succeeded.GetProperty("error").GetProperty("code").GetInt32());

        var renewed = await Tool("heartbeat_lease", new
        {
            leaseId, expectedFence = fence, expiresAt = DateTimeOffset.UtcNow.AddMinutes(30).ToString("O"),
        });
        Assert.Equal(-32009, renewed.GetProperty("error").GetProperty("code").GetInt32());

        var released = McpJson.Payload(await Tool("release_lease", new { leaseId, expectedFence = fence }));
        Assert.True(released.GetProperty("released").GetBoolean());

        var again = await Tool("request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/api",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O"), idempotencyKey = "lease-after",
        });
        Assert.Equal(-32009, again.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Part5_rest_renew_and_release_require_the_holding_runtime()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "lock", "part5");
        Guid leaseId, runtimeId, otherRuntimeId;
        long fence;
        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            var baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", [], [], ["criterion"], 1));
            var pinned = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            var campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [pinned], "Build", "Mediated", "camp-part5"));
            runtimeId = await services.GetRequiredService<IRuntimeRegistry>().RegisterAsync(owner,
                new RuntimeRegistration(seed.Executor.Id.Value, "laptop", "1.0", ["code.write"], $"attest-{Guid.NewGuid():N}"));
            otherRuntimeId = await services.GetRequiredService<IRuntimeRegistry>().RegisterAsync(owner,
                new RuntimeRegistration(seed.ExecutorB.Id.Value, "other-laptop", "1.0", ["code.write"], $"attest-b-{Guid.NewGuid():N}"));
            var packageId = await services.GetRequiredService<IParticipationScheduler>().CreatePackageAsync(owner,
                new PackageDraft(campaignId, baselineId, "Implement", [], [], [], [seed.RootRevision.Id.Value]));
            var lease = await services.GetRequiredService<ILeaseAuthority>().AcquireAsync(owner,
                new LeaseRequest(packageId, runtimeId, "paths:/api", DateTimeOffset.UtcNow.AddMinutes(20), 0, "lease-part5"));
            leaseId = lease.Id;
            fence = lease.Fence;
        }

        using var holder = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var other = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        using var bare = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var renewUrl = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination/leases/{leaseId}/renew";
        var releaseUrl = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination/leases/{leaseId}/release";
        var renewBody = new { expectedFence = fence, expiresAt = DateTimeOffset.UtcNow.AddMinutes(40) };
        var releaseBody = new { expectedFence = fence };

        using (var missing = await bare.PostAsJsonAsync(renewUrl, renewBody))
            Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);

        other.DefaultRequestHeaders.Add("X-Runtime-Id", otherRuntimeId.ToString());
        using (var wrong = await other.PostAsJsonAsync(renewUrl, renewBody))
            Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);

        holder.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeId.ToString());
        using (var renewed = await holder.PostAsJsonAsync(renewUrl, renewBody))
        {
            Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
            using var doc = await renewed.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.Equal("Active", doc!.RootElement.GetProperty("state").GetString());
            Assert.Equal(runtimeId, doc.RootElement.GetProperty("runtimeId").GetGuid());
        }

        using (var missingRelease = await bare.PostAsJsonAsync(releaseUrl, releaseBody))
            Assert.Equal(HttpStatusCode.Forbidden, missingRelease.StatusCode);
        using (var wrongRelease = await other.PostAsJsonAsync(releaseUrl, releaseBody))
            Assert.Equal(HttpStatusCode.Forbidden, wrongRelease.StatusCode);
        using (var released = await holder.PostAsJsonAsync(releaseUrl, releaseBody))
            Assert.Equal(HttpStatusCode.NoContent, released.StatusCode);
    }

    [Fact]
    public async Task Part6_holding_runtime_can_heartbeat_while_the_plan_is_open()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "lock", "part6");
        Guid baselineId, campaignId;
        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", [], [], ["criterion"], 1));
            var pinned = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [pinned], "Build", "Mediated", "camp-part6"));
        }

        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var id = 0;
        Task<JsonElement> Tool(string name, object arguments) =>
            CallAsync(agent, url, ++id, McpMethods.CallTool, new { name, arguments });

        var runtimeId = McpJson.Payload(await Tool("register_runtime", new
        {
            runtimeClass = "laptop", protocolVersion = McpServer.ProtocolVersion,
            capabilities = new[] { "code.write" }, attestationRef = $"attest-part6-{Guid.NewGuid():N}",
        })).GetProperty("id").GetGuid();
        agent.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeId.ToString());

        var packageId = McpJson.Payload(await Tool("create_work_package", new
        {
            campaignId, baselineId, objective = "Open plan",
            implementsRevisionIds = new[] { seed.RootRevision.Id.Value },
        })).GetProperty("id").GetGuid();
        var lease = McpJson.Payload(await Tool("request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/open",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O"), idempotencyKey = "lease-part6",
        }));
        var renewedUntil = DateTimeOffset.UtcNow.AddMinutes(40);
        var heartbeat = McpJson.Payload(await Tool("heartbeat_lease", new
        {
            leaseId = lease.GetProperty("id").GetGuid(),
            expectedFence = lease.GetProperty("fence").GetInt64(),
            expiresAt = renewedUntil.ToString("O"),
        }));

        Assert.Equal("Active", heartbeat.GetProperty("state").GetString());
        Assert.Equal(runtimeId, heartbeat.GetProperty("runtimeId").GetGuid());
        Assert.True(heartbeat.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(30));
    }

    [Fact]
    public async Task Part7_expired_active_lease_frees_its_scope()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "lock", "part7");
        Guid baselineId, campaignId;
        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", [], [], ["criterion"], 1));
            var pinned = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [pinned], "Build", "Mediated", "camp-part7"));
        }

        using var holder = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var other = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var id = 0;
        Task<JsonElement> Tool(HttpClient client, string name, object arguments) =>
            CallAsync(client, url, ++id, McpMethods.CallTool, new { name, arguments });

        var runtimeA = McpJson.Payload(await Tool(holder, "register_runtime", new
        {
            runtimeClass = "laptop-a", protocolVersion = McpServer.ProtocolVersion,
            capabilities = new[] { "code.write" }, attestationRef = $"attest-a-{Guid.NewGuid():N}",
        })).GetProperty("id").GetGuid();
        holder.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeA.ToString());
        var runtimeB = McpJson.Payload(await Tool(other, "register_runtime", new
        {
            runtimeClass = "laptop-b", protocolVersion = McpServer.ProtocolVersion,
            capabilities = new[] { "code.write" }, attestationRef = $"attest-b-{Guid.NewGuid():N}",
        })).GetProperty("id").GetGuid();
        other.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeB.ToString());

        var packageId = McpJson.Payload(await Tool(holder, "create_work_package", new
        {
            campaignId, baselineId, objective = "Expiry",
            implementsRevisionIds = new[] { seed.RootRevision.Id.Value },
        })).GetProperty("id").GetGuid();
        var firstId = McpJson.Payload(await Tool(holder, "request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/billing",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(20).ToString("O"), idempotencyKey = "lease-expiring",
        })).GetProperty("id").GetGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var row = await db.TaskLeases.SingleAsync(lease => lease.Id == new LeaseId(firstId));
            db.Entry(row).Property(nameof(TaskLease.ExpiresAt)).CurrentValue = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var taken = McpJson.Payload(await Tool(other, "request_assignment", new
        {
            workPackageId = packageId, resourceScope = "paths:/billing",
            expiresAt = DateTimeOffset.UtcNow.AddMinutes(20).ToString("O"), idempotencyKey = "lease-after-expiry",
        }));
        Assert.NotEqual(firstId, taken.GetProperty("id").GetGuid());
        Assert.Equal(runtimeB, taken.GetProperty("runtimeId").GetGuid());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var expired = await db.TaskLeases.SingleAsync(lease => lease.Id == new LeaseId(firstId));
            Assert.Equal(LeaseStatus.Expired, expired.Status);
        }
    }

    [Fact]
    public async Task Part4_channel_message_does_not_become_a_plan()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "lock", "part4");
        Guid campaignId;
        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            var baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", [], [], ["criterion"], 1));
            var pinned = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [pinned], "Build", "Mediated", "camp-part4"));
        }

        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var runtimeId = McpJson.Payload(await CallAsync(agent,
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc",
            1, McpMethods.CallTool, new
            {
                name = "register_runtime",
                arguments = new
                {
                    runtimeClass = "laptop", protocolVersion = McpServer.ProtocolVersion,
                    capabilities = new[] { "code.write" }, attestationRef = $"attest-part4-{Guid.NewGuid():N}",
                },
            })).GetProperty("id").GetGuid();
        agent.DefaultRequestHeaders.Add("X-Runtime-Id", runtimeId.ToString());
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        var channelId = McpJson.Payload(await CallAsync(agent, url, 2, McpMethods.CallTool, new
        {
            name = "open_channel",
            arguments = new { channelType = "Campaign", campaignId },
        })).GetProperty("id").GetGuid();

        int knowledgeBefore;
        using (var before = _factory.Services.CreateScope())
        {
            knowledgeBefore = await before.ServiceProvider.GetRequiredService<DevWeaveDbContext>()
                .KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id);
        }

        McpJson.Payload(await CallAsync(agent, url, 3, McpMethods.CallTool, new
        {
            name = "send_project_message",
            arguments = new
            {
                channelId,
                messageType = "Brainstorm",
                payload = new { title = "Secret billing idea", knowledge = new[] { new { key = "billing" } } },
                idempotencyKey = "brainstorm-1",
            },
        }));

        using (var after = _factory.Services.CreateScope())
        {
            var db = after.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var knowledgeAfter = await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id);
            Assert.Equal(knowledgeBefore, knowledgeAfter);
            Assert.DoesNotContain(await db.KnowledgeItems.Where(item => item.ProjectId == seed.Project.Id).ToListAsync(),
                item => item.Key == "billing" || item.Title == "Secret billing idea");
        }

        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var outline = McpJson.Payload(await CallAsync(planner, url, 4, McpMethods.CallTool, new
        {
            name = "read_plan_outline",
            arguments = new { },
        })).ToString();
        Assert.DoesNotContain("Secret billing idea", outline, StringComparison.Ordinal);
        Assert.DoesNotContain("billing", outline, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> CallAsync(
        HttpClient client, string url, int id, string method, object? @params)
    {
        using var response = await client.PostAsJsonAsync(url, new JsonRpcRequest("2.0", id, method, @params));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return doc!.RootElement.Clone();
    }

    private static async Task<HashSet<string>> ToolNamesAsync(HttpClient client, string url, int id)
    {
        var listed = await CallAsync(client, url, id, McpMethods.ListTools, new { });
        return McpJson.Payload(listed).GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)
            .ToHashSet();
    }

    [Fact]
    public async Task Claim_next_ready_work_item_follows_the_dependency_graph_priority_and_filters()
    {
        var seed = await SeedAsync();
        var key = Guid.NewGuid().ToString("N")[..6];
        Guid milestoneId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var milestone = Milestone.Create(seed.Tenant.Id, seed.Project.Id, $"m1-{key}", "First release", null, seed.Owner.Id);
            WorkItem Item(string name, WorkPriority priority, MilestoneId? m) =>
                WorkItem.Create(seed.Tenant.Id, seed.Project.Id, $"{name}-{key}", $"Work {name}", "Do it", m, null, null, priority, seed.Owner.Id);
            var a = Item("A", WorkPriority.Normal, milestone.Id);
            var b = Item("B", WorkPriority.Critical, milestone.Id); // depends on A, so not ready first
            var c = Item("C", WorkPriority.High, null);
            var d = Item("D", WorkPriority.Low, milestone.Id);
            db.AddRange(milestone, a, b, c, d);
            db.Add(WorkItemDependency.Create(seed.Tenant.Id, seed.Project.Id, b.Id, a.Id, seed.Owner.Id));
            await db.SaveChangesAsync();
            milestoneId = milestone.Id.Value;
        }

        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var executorB = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var id = 1;

        async Task<JsonElement> ClaimAsync(HttpClient client, object args) =>
            McpJson.Payload(await CallAsync(client, url, id++, McpMethods.CallTool,
                new { name = "claim_next_ready_work_item", arguments = WithEstimate(args) }));

        // B has the highest priority but is waiting on A, so the highest-priority READY item is C.
        var first = await ClaimAsync(executor, new { });
        Assert.True(first.GetProperty("claimed").GetBoolean());
        Assert.Equal($"C-{key}", first.GetProperty("workItem").GetProperty("key").GetString());
        Assert.Equal("InProgress", first.GetProperty("workItem").GetProperty("reportedState").GetString());
        Assert.Equal(2, first.GetProperty("remainingReady").GetInt32());
        Assert.Empty(first.GetProperty("dependsOn").EnumerateArray());

        // The next agent is handed a different item, and told what completing it unblocks.
        var second = await ClaimAsync(executorB, new { });
        Assert.Equal($"A-{key}", second.GetProperty("workItem").GetProperty("key").GetString());
        var unblocks = Assert.Single(second.GetProperty("dependents").EnumerateArray());
        Assert.Equal($"B-{key}", unblocks.GetProperty("key").GetString());
        Assert.Equal(1, second.GetProperty("summary").GetProperty("waitingOnDependencies").GetInt32());

        // Filters narrow the choice. Only D is left and it is Low, so a High minimum finds nothing ready; the
        // refusal explains itself and shows what this agent already holds.
        var none = await ClaimAsync(executor, new { minPriority = "High" });
        Assert.False(none.GetProperty("claimed").GetBoolean());
        Assert.Equal("no-ready-work", none.GetProperty("reason").GetString());
        Assert.Equal(new[] { $"C-{key}" }, none.GetProperty("alreadyHeld").EnumerateArray().Select(e => e.GetString()).ToArray());

        var third = await ClaimAsync(executor, new { milestoneKey = $"m1-{key}", minPriority = "low" });
        Assert.Equal($"D-{key}", third.GetProperty("workItem").GetProperty("key").GetString());
        var empty = await ClaimAsync(executor, new { milestoneId });
        Assert.False(empty.GetProperty("claimed").GetBoolean());
        Assert.Contains("waiting on dependencies", empty.GetProperty("hint").GetString(), StringComparison.Ordinal);

        // Finishing A makes B ready; the claim carries A as a completed dependency.
        _ = McpJson.Payload(await CallAsync(planner, url, id++, McpMethods.CallTool, new
        {
            name = "report_work_item",
            arguments = new { key = $"A-{key}", state = "done", reason = "Finished" },
        }));
        var afterwards = await ClaimAsync(executorB, new { });
        Assert.Equal($"B-{key}", afterwards.GetProperty("workItem").GetProperty("key").GetString());
        var dependency = Assert.Single(afterwards.GetProperty("dependsOn").EnumerateArray());
        Assert.Equal($"A-{key}", dependency.GetProperty("key").GetString());
        Assert.Equal("Completed", dependency.GetProperty("reportedState").GetString());

        // Bad input is refused with the usual codes rather than guessed at.
        var badPriority = await CallAsync(executor, url, id++, McpMethods.CallTool,
            new { name = "claim_next_ready_work_item", arguments = WithEstimate(new { minPriority = "urgent" }) });
        Assert.Equal(-32602, badPriority.GetProperty("error").GetProperty("code").GetInt32());
        var badMilestone = await CallAsync(executor, url, id++, McpMethods.CallTool,
            new { name = "claim_next_ready_work_item", arguments = WithEstimate(new { milestoneKey = "nope" }) });
        Assert.Equal(-32004, badMilestone.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Agents_asking_at_the_same_moment_are_never_handed_the_same_work_item()
    {
        var seed = await SeedAsync();
        var key = Guid.NewGuid().ToString("N")[..6];
        const int perAgent = 4;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            for (var i = 0; i < perAgent * 3; i++)
                db.Add(WorkItem.Create(seed.Tenant.Id, seed.Project.Id, $"W{i:00}-{key}", $"Work {i}", "Do it",
                    null, null, null, WorkPriority.Normal, seed.Owner.Id));
            await db.SaveChangesAsync();
        }

        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var agents = new[] { seed.Executor.Id, seed.ExecutorB.Id, seed.Planner.Id };

        // Three agents each take four items, all asking at once. The planner may claim too: either role can.
        var claims = await Task.WhenAll(agents.Select(async agentId =>
        {
            using var client = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, agentId.Value);
            var taken = new List<string>();
            for (var n = 0; n < perAgent; n++)
            {
                var payload = McpJson.Payload(await CallAsync(client, url, n + 1, McpMethods.CallTool,
                    new { name = "claim_next_ready_work_item", arguments = WithEstimate(new { }) }));
                Assert.True(payload.GetProperty("claimed").GetBoolean(), "Every ask should be answered with an item.");
                taken.Add(payload.GetProperty("workItem").GetProperty("key").GetString()!);
            }

            return taken;
        }));

        var all = claims.SelectMany(c => c).ToList();
        Assert.Equal(perAgent * 3, all.Count);
        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>A scripted agent: what it does with each piece of work it is given.</summary>
    private sealed class ScriptedExecutor(Func<DevWeave.AgentClient.ClaimedWork, DevWeave.AgentClient.WorkProgress, CancellationToken,
        Task<DevWeave.AgentClient.WorkOutcome>> script) : DevWeave.AgentClient.IWorkExecutor
    {
        public Task<DevWeave.AgentClient.WorkOutcome> ExecuteAsync(DevWeave.AgentClient.ClaimedWork work,
            DevWeave.AgentClient.WorkProgress progress, CancellationToken ct) => script(work, progress, ct);
    }

    private DevWeave.AgentClient.WorkerLoop WorkerFor(Seed seed, Guid agentId, DevWeave.AgentClient.IWorkExecutor executor,
        TimeSpan? heartbeat = null)
    {
        var http = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, agentId);
        return new DevWeave.AgentClient.WorkerLoop(
            new DevWeave.AgentClient.DevWeaveMcpClient(http, seed.Tenant.Id.Value, seed.Project.Id.Value),
            executor,
            new DevWeave.AgentClient.WorkerOptions { HeartbeatInterval = heartbeat ?? TimeSpan.FromMinutes(1) });
    }

    private async Task<Dictionary<string, WorkItem>> WorkByKeyAsync(Seed seed)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        return await db.WorkItems.AsNoTracking().Where(i => i.ProjectId == seed.Project.Id).ToDictionaryAsync(i => i.Key);
    }

    [Fact]
    public async Task Two_worker_loops_share_a_backlog_without_colliding_and_respect_dependencies()
    {
        var seed = await SeedAsync();
        var key = Guid.NewGuid().ToString("N")[..6];
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var items = Enumerable.Range(0, 6).Select(i => WorkItem.Create(seed.Tenant.Id, seed.Project.Id,
                $"I{i}-{key}", $"Independent {i}", "Do it", null, null, null, WorkPriority.Normal, seed.Owner.Id)).ToList();
            var first = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, $"A-{key}", "First", "Do it", null, null, null,
                WorkPriority.Normal, seed.Owner.Id);
            var second = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, $"B-{key}", "Second", "Do it", null, null, null,
                WorkPriority.Normal, seed.Owner.Id);
            db.AddRange(items);
            db.AddRange(first, second);
            db.Add(WorkItemDependency.Create(seed.Tenant.Id, seed.Project.Id, second.Id, first.Id, seed.Owner.Id));
            await db.SaveChangesAsync();
        }

        var order = new System.Collections.Concurrent.ConcurrentQueue<string>();
        DevWeave.AgentClient.IWorkExecutor Executor() => new ScriptedExecutor(async (work, _, _) =>
        {
            order.Enqueue("start " + work.Key);
            // Work without a design item comes with a bundle too. It says that the description is all there is.
            if (work.Bundle?.GetProperty("warnings").GetArrayLength() != 1)
                return DevWeave.AgentClient.WorkOutcome.Failed("The bundle is missing.");
            await Task.Delay(30);
            order.Enqueue("done " + work.Key);
            return DevWeave.AgentClient.WorkOutcome.Completed($"Finished {work.Key}");
        });

        // Both agents drain the backlog at once. B waits for A, so whoever is idle asks again until it is ready.
        async Task<IReadOnlyList<DevWeave.AgentClient.RunResult>> DrainAsync(Guid agentId)
        {
            var worker = WorkerFor(seed, agentId, Executor());
            var all = new List<DevWeave.AgentClient.RunResult>();
            for (var attempt = 0; attempt < 40; attempt++)
            {
                all.AddRange(await worker.RunUntilIdleAsync());
                if ((await WorkByKeyAsync(seed)).Values.All(w => w.ReportedState == ReportedExecutionState.Completed))
                    break;
                await Task.Delay(50);
            }
            return all;
        }

        var runs = await Task.WhenAll(DrainAsync(seed.Executor.Id.Value), DrainAsync(seed.ExecutorB.Id.Value));

        var taken = runs.SelectMany(r => r).Where(r => r.Status == DevWeave.AgentClient.RunStatus.Completed)
            .Select(r => r.Work!.Key).ToList();
        Assert.Equal(8, taken.Count);
        Assert.Equal(8, taken.Distinct(StringComparer.Ordinal).Count());
        Assert.All(runs, r => Assert.NotEmpty(r));
        Assert.All((await WorkByKeyAsync(seed)).Values, w => Assert.Equal(ReportedExecutionState.Completed, w.ReportedState));
        var log = order.ToList();
        Assert.True(log.IndexOf($"done A-{key}") < log.IndexOf($"start B-{key}"), "B must not start before A is done.");
    }

    [Fact]
    public async Task A_worker_that_fails_gives_work_back_and_a_deliberate_failure_is_reported()
    {
        var seed = await SeedAsync();
        var key = Guid.NewGuid().ToString("N")[..6];
        await SeedSingleWorkItemAsync(seed, $"T-{key}");

        // A crash is not the work's fault: it goes back to the pool for another agent.
        var crashing = WorkerFor(seed, seed.Executor.Id.Value,
            new ScriptedExecutor((_, _, _) => throw new InvalidOperationException("model unavailable")));
        var crashed = await crashing.RunOnceAsync();
        Assert.Equal(DevWeave.AgentClient.RunStatus.GivenBack, crashed.Status);
        Assert.Equal(ReportedExecutionState.NotStarted, (await WorkByKeyAsync(seed))[$"T-{key}"].ReportedState);

        // Another agent takes it, tries and says it cannot be done: that is reported, not hidden.
        var failing = WorkerFor(seed, seed.ExecutorB.Id.Value, new ScriptedExecutor((_, _, _) =>
            Task.FromResult(DevWeave.AgentClient.WorkOutcome.Failed("The API it needs does not exist."))));
        var failed = await failing.RunOnceAsync();
        Assert.Equal(DevWeave.AgentClient.RunStatus.Failed, failed.Status);
        Assert.Equal(ReportedExecutionState.Failed, (await WorkByKeyAsync(seed))[$"T-{key}"].ReportedState);

        // Nothing is left ready, and the worker says so instead of looping.
        var idle = await WorkerFor(seed, seed.Executor.Id.Value, new ScriptedExecutor((_, _, _) =>
            Task.FromResult(DevWeave.AgentClient.WorkOutcome.Completed("x")))).RunOnceAsync();
        Assert.Equal(DevWeave.AgentClient.RunStatus.NothingReady, idle.Status);

        // An execution agent may report what it holds, but not work nobody has given it.
        await SeedSingleWorkItemAsync(seed, $"U-{key}");
        using var executorClient = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var refused = await CallAsync(executorClient, url, 1, McpMethods.CallTool,
            new { name = "report_work_item", arguments = new { key = $"U-{key}", state = "done", reason = "Not mine" } });
        Assert.Equal(-32003, refused.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(ReportedExecutionState.NotStarted, (await WorkByKeyAsync(seed))[$"U-{key}"].ReportedState);
    }

    [Fact]
    public async Task A_worker_stops_and_reports_nothing_when_another_agent_took_its_claim_over()
    {
        var seed = await SeedAsync();
        var key = $"L-{Guid.NewGuid().ToString("N")[..6]}";
        await SeedSingleWorkItemAsync(seed, key);

        var started = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        var slow = WorkerFor(seed, seed.Executor.Id.Value, new ScriptedExecutor(async (_, progress, ct) =>
        {
            progress.Note = "Reading the code.";
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelled.SetResult(); throw; }
            return DevWeave.AgentClient.WorkOutcome.Completed("unreachable");
        }), heartbeat: TimeSpan.FromMilliseconds(150));
        var running = slow.RunOnceAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(20));

        // The agent overruns badly, so the next agent that asks takes the work over.
        await SetDeadlineAsync(key, DateTimeOffset.UtcNow.AddMinutes(-20));
        var takeover = await WorkerFor(seed, seed.ExecutorB.Id.Value, new ScriptedExecutor((_, _, _) =>
            Task.FromResult(DevWeave.AgentClient.WorkOutcome.GiveBack("Leave it for now.")))).RunOnceAsync();
        Assert.Equal(DevWeave.AgentClient.RunStatus.GivenBack, takeover.Status);
        Assert.True(takeover.Work!.Reclaimed);

        // Its next heartbeat is refused, so it abandons the work and does not report or release what is not its own.
        var result = await running.WaitAsync(TimeSpan.FromSeconds(20));
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(DevWeave.AgentClient.RunStatus.ClaimLost, result.Status);
        Assert.Equal(ReportedExecutionState.NotStarted, (await WorkByKeyAsync(seed))[key].ReportedState);
    }

    [Fact]
    public async Task A_worker_that_needs_longer_moves_its_own_deadline_with_its_next_heartbeat()
    {
        var seed = await SeedAsync();
        var key = $"X-{Guid.NewGuid().ToString("N")[..6]}";
        await SeedSingleWorkItemAsync(seed, key);

        DateTimeOffset? promised = null, moved = null;
        var worker = WorkerFor(seed, seed.Executor.Id.Value, new ScriptedExecutor(async (_, progress, ct) =>
        {
            promised = (await WorkByKeyAsync(seed))[key].EstimatedFinishBy;
            progress.Note = "Harder than expected.";
            progress.RequestMoreTime(120);
            // Until a heartbeat has arrived. How long that takes depends on how busy the machine is, so only give up after long enough.
            for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(60) && (moved is null || moved == promised);)
            {
                await Task.Delay(100, ct);
                moved = (await WorkByKeyAsync(seed))[key].EstimatedFinishBy;
            }
            return DevWeave.AgentClient.WorkOutcome.Completed("Done, late.");
        }), heartbeat: TimeSpan.FromMilliseconds(100));

        var result = await worker.RunOnceAsync();

        Assert.Equal(DevWeave.AgentClient.RunStatus.Completed, result.Status);
        Assert.NotNull(promised);
        Assert.NotNull(moved);
        // The first estimate was the default 60 minutes; the heartbeat replaced it with the 120 the agent asked for.
        Assert.True(promised < DateTimeOffset.UtcNow.AddMinutes(61));
        Assert.True(moved > promised!.Value.AddMinutes(30), "The deadline should have moved out.");
    }

    /// <summary>Adds the estimate every claim must carry unless the test sets its own.</summary>
    private static System.Text.Json.Nodes.JsonObject WithEstimate(object args, int min = 5, int max = 30)
    {
        var node = JsonSerializer.SerializeToNode(args)!.AsObject();
        if (!node.ContainsKey("estimateMinMinutes"))
            node["estimateMinMinutes"] = min;
        if (!node.ContainsKey("estimateMaxMinutes"))
            node["estimateMaxMinutes"] = max;
        return node;
    }

    private async Task<Guid> SeedSingleWorkItemAsync(Seed seed, string key)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var item = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, key, "Work", "Do it", null, null, null,
            WorkPriority.Normal, seed.Owner.Id);
        db.Add(item);
        await db.SaveChangesAsync();
        return item.Id.Value;
    }

    /// <summary>Moves a claim's deadline, standing in for the clock moving on, without waiting minutes in a test.</summary>
    private async Task SetDeadlineAsync(string key, DateTimeOffset by)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        await db.WorkItems.Where(i => i.Key == key).ExecuteUpdateAsync(
            set => set.SetProperty(i => i.EstimatedFinishBy, (DateTimeOffset?)by));
    }

    [Fact]
    public async Task A_claim_must_carry_an_estimate_and_everyone_can_see_the_promised_window()
    {
        var seed = await SeedAsync();
        var key = "E-" + Guid.NewGuid().ToString("N")[..6];
        await SeedSingleWorkItemAsync(seed, key);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var id = 1;

        async Task<JsonElement> RefusedAsync(object arguments)
        {
            var envelope = await CallAsync(executor, url, id++, McpMethods.CallTool,
                new { name = "claim_next_ready_work_item", arguments });
            Assert.Equal(-32602, envelope.GetProperty("error").GetProperty("code").GetInt32());
            return envelope.GetProperty("error");
        }

        // No estimate, an upper bound below the lower, and one over the policy cap are all refused.
        Assert.Contains("estimate", (await RefusedAsync(new { })).GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        await RefusedAsync(new { estimateMinMinutes = 30, estimateMaxMinutes = 10 });
        Assert.Contains("cannot exceed", (await RefusedAsync(new { estimateMinMinutes = 1, estimateMaxMinutes = 100000 }))
            .GetProperty("message").GetString(), StringComparison.Ordinal);

        var claimed = McpJson.Payload(await CallAsync(executor, url, id++, McpMethods.CallTool, new
        {
            name = "claim_next_ready_work_item",
            arguments = new { estimateMinMinutes = 10, estimateMaxMinutes = 45 },
        }));
        Assert.True(claimed.GetProperty("claimed").GetBoolean());
        var claim = claimed.GetProperty("workItem").GetProperty("claim");
        Assert.Equal("Held", claim.GetProperty("state").GetString());
        var from = claim.GetProperty("expectedFinishFrom").GetDateTimeOffset();
        var by = claim.GetProperty("expectedFinishBy").GetDateTimeOffset();
        Assert.InRange((by - from).TotalMinutes, 34, 36);
        Assert.InRange((by - DateTimeOffset.UtcNow).TotalMinutes, 44, 46);

        // Another agent sees who holds it and the window they promised.
        var listed = McpJson.Payload(await CallAsync(planner, url, id++, McpMethods.CallTool,
            new { name = "list_work_items", arguments = new { } }));
        var seen = listed.GetProperty("workItems").EnumerateArray().Single(w => w.GetProperty("key").GetString() == key);
        Assert.Equal(seed.Executor.Id.Value, seen.GetProperty("claim").GetProperty("holderId").GetGuid());
        Assert.Equal(by, seen.GetProperty("claim").GetProperty("expectedFinishBy").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Heartbeats_extend_the_deadline_and_release_returns_work_to_the_pool()
    {
        var seed = await SeedAsync();
        var key = "H-" + Guid.NewGuid().ToString("N")[..6];
        await SeedSingleWorkItemAsync(seed, key);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var executorB = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        var id = 1;

        Task<JsonElement> Call(HttpClient client, string tool, object arguments) =>
            CallAsync(client, url, id++, McpMethods.CallTool, new { name = tool, arguments });

        var first = McpJson.Payload(await Call(executor, "claim_next_ready_work_item", new { estimateMinMinutes = 5, estimateMaxMinutes = 20 }));
        var originalBy = first.GetProperty("workItem").GetProperty("claim").GetProperty("expectedFinishBy").GetDateTimeOffset();

        // A bare note records progress and leaves the promised deadline alone.
        var note = McpJson.Payload(await Call(executor, "heartbeat_work_item", new { key, note = "Schema done" }));
        Assert.Equal(originalBy, note.GetProperty("item").GetProperty("claim").GetProperty("expectedFinishBy").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));

        // A new estimate moves the deadline out.
        var extended = McpJson.Payload(await Call(executor, "heartbeat_work_item",
            new { key, note = "Harder than expected", remainingMinMinutes = 20, remainingMaxMinutes = 90 }));
        Assert.True(extended.GetProperty("item").GetProperty("claim").GetProperty("expectedFinishBy").GetDateTimeOffset() > originalBy.AddMinutes(60));

        // Only the holder can send progress or give the work up; the other agent is told it is not theirs.
        var foreignBeat = await Call(executorB, "heartbeat_work_item", new { key, note = "not mine" });
        Assert.Equal(-32009, foreignBeat.GetProperty("error").GetProperty("code").GetInt32());
        var foreignRelease = await Call(executorB, "release_work_item", new { key, reason = "not mine" });
        Assert.Equal(-32009, foreignRelease.GetProperty("error").GetProperty("code").GetInt32());

        // Releasing returns it to the pool with no holder or window, and another agent can now take it.
        var released = McpJson.Payload(await Call(executor, "release_work_item", new { key, reason = "Cannot finish this" }));
        Assert.Equal("NotStarted", released.GetProperty("item").GetProperty("reportedState").GetString());
        Assert.Equal("None", released.GetProperty("item").GetProperty("claim").GetProperty("state").GetString());

        var retaken = McpJson.Payload(await Call(executorB, "claim_next_ready_work_item", new { estimateMinMinutes = 5, estimateMaxMinutes = 30 }));
        Assert.True(retaken.GetProperty("claimed").GetBoolean());
        Assert.False(retaken.GetProperty("reclaimed").GetBoolean());
        Assert.Equal(key, retaken.GetProperty("workItem").GetProperty("key").GetString());
    }

    [Fact]
    public async Task Work_past_its_deadline_is_warned_then_taken_over_then_handed_to_a_person()
    {
        var seed = await SeedAsync();
        var key = "X-" + Guid.NewGuid().ToString("N")[..6];
        var itemId = await SeedSingleWorkItemAsync(seed, key);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var executorB = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        var id = 1;

        Task<JsonElement> Call(HttpClient client, string tool, object arguments) =>
            CallAsync(client, url, id++, McpMethods.CallTool, new { name = tool, arguments });
        async Task<JsonElement> ClaimAsync(HttpClient client) =>
            McpJson.Payload(await Call(client, "claim_next_ready_work_item", new { estimateMinMinutes = 1, estimateMaxMinutes = 10 }));
        async Task<string> StateAsync(HttpClient client) =>
            McpJson.Payload(await Call(client, "list_work_items", new { })).GetProperty("workItems").EnumerateArray()
                .Single(w => w.GetProperty("key").GetString() == key).GetProperty("claim").GetProperty("state").GetString()!;

        // The holder takes it with a 10-minute deadline.
        Assert.True((await ClaimAsync(executor)).GetProperty("claimed").GetBoolean());
        Assert.Equal("Held", await StateAsync(executorB));

        // Just past the deadline it is only overdue: a warning, and nobody may take it yet.
        await SetDeadlineAsync(key, DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.Equal("Overdue", await StateAsync(executorB));
        var tooSoon = await ClaimAsync(executorB);
        Assert.False(tooSoon.GetProperty("claimed").GetBoolean());

        // Well past it the work is stale, and the next agent that asks takes it over and gives its own estimate.
        await SetDeadlineAsync(key, DateTimeOffset.UtcNow.AddMinutes(-20));
        Assert.Equal("Stale", await StateAsync(executorB));
        var takeover = await ClaimAsync(executorB);
        Assert.True(takeover.GetProperty("claimed").GetBoolean());
        Assert.True(takeover.GetProperty("reclaimed").GetBoolean());
        Assert.Equal(seed.Executor.Id.Value, takeover.GetProperty("previousHolder").GetGuid());
        Assert.Equal(1, takeover.GetProperty("workItem").GetProperty("claim").GetProperty("reclaimCount").GetInt32());

        // The agent that lost the work is told so when it next reports progress, and stops.
        var lost = await Call(executor, "heartbeat_work_item", new { key, note = "still here?" });
        Assert.Equal(-32009, lost.GetProperty("error").GetProperty("code").GetInt32());

        // It goes quiet again and is taken back once more; the second takeover is the last the policy allows.
        await SetDeadlineAsync(key, DateTimeOffset.UtcNow.AddMinutes(-20));
        var second = await ClaimAsync(executor);
        Assert.True(second.GetProperty("reclaimed").GetBoolean());
        Assert.Equal(2, second.GetProperty("workItem").GetProperty("claim").GetProperty("reclaimCount").GetInt32());

        // Quiet a third time: no agent may take it. It is reported for a person, and the hint says so.
        await SetDeadlineAsync(key, DateTimeOffset.UtcNow.AddMinutes(-20));
        Assert.Equal("NeedsAttention", await StateAsync(executorB));
        var stuck = await ClaimAsync(executorB);
        Assert.False(stuck.GetProperty("claimed").GetBoolean());
        Assert.Equal(new[] { key }, stuck.GetProperty("needsAttention").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Contains("waiting on a person", stuck.GetProperty("hint").GetString(), StringComparison.Ordinal);

        // The owner releases it, and it is ordinary ready work again with the takeover count reset.
        using (var scope = _factory.Services.CreateScope())
        {
            var transition = scope.ServiceProvider.GetRequiredService<DevWeave.Application.Lifecycle.TransitionWorkItem>();
            var item = (await scope.ServiceProvider.GetRequiredService<DevWeave.Application.Lifecycle.ListWorkItems>()
                .ExecuteAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id)).Single(d => d.Item.Key == key).Item;
            var change = await transition.ReleaseAsync(seed.Tenant.Id, seed.Project.Id, item.Id, seed.Owner.Id,
                "Agents stopped responding; returning to the pool", item.Version);
            Assert.Equal(0, change.Item.ReclaimCount);
            Assert.Null(change.Item.ReportedBy);
        }

        var fresh = await ClaimAsync(executorB);
        Assert.True(fresh.GetProperty("claimed").GetBoolean());
        Assert.False(fresh.GetProperty("reclaimed").GetBoolean());
        Assert.Equal(itemId, fresh.GetProperty("workItem").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task An_owner_sees_every_claim_in_the_work_list_and_can_release_stuck_work()
    {
        var seed = await SeedAsync();
        var key = "R-" + Guid.NewGuid().ToString("N")[..6];
        await SeedSingleWorkItemAsync(seed, key);
        var mcpUrl = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var workPath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/work-items";
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);

        McpJson.Payload(await CallAsync(executor, mcpUrl, 1, McpMethods.CallTool, new
        {
            name = "claim_next_ready_work_item",
            arguments = new { estimateMinMinutes = 1, estimateMaxMinutes = 10 },
        }));

        async Task<JsonElement> ListedAsync()
        {
            using var response = await owner.GetAsync(workPath);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>();
            return doc!.RootElement.EnumerateArray().Single(w => w.GetProperty("key").GetString() == key).Clone();
        }

        // The work list the owner already uses shows who holds the work and when they promised to finish.
        var held = await ListedAsync();
        Assert.Equal("Held", held.GetProperty("claim").GetProperty("state").GetString());
        Assert.Equal(seed.Executor.Id.Value, held.GetProperty("claim").GetProperty("holderId").GetGuid());
        Assert.True(held.GetProperty("claim").TryGetProperty("expectedFinishBy", out _));

        // Far past the deadline the owner sees it flagged, and can release it to the pool.
        await SetDeadlineAsync(key, DateTimeOffset.UtcNow.AddHours(-3));
        var stuck = await ListedAsync();
        Assert.Equal("NeedsAttention", stuck.GetProperty("claim").GetProperty("state").GetString());

        using var released = await owner.PostAsJsonAsync($"{workPath}/{stuck.GetProperty("id").GetGuid()}/release",
            new { reason = "Agent stopped responding", expectedVersion = stuck.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, released.StatusCode);
        var after = await ListedAsync();
        Assert.Equal("NotStarted", after.GetProperty("reportedState").GetString());
        Assert.Equal("None", after.GetProperty("claim").GetProperty("state").GetString());

        // Releasing work nobody holds is refused rather than silently succeeding.
        using var again = await owner.PostAsJsonAsync($"{workPath}/{after.GetProperty("id").GetGuid()}/release",
            new { reason = "again", expectedVersion = after.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task An_agent_records_proof_for_a_criterion_of_work_it_built_and_only_a_person_accepts_it()
    {
        var seed = await SeedAsync();
        Guid requirementId;
        var key = Guid.NewGuid().ToString("N")[..8];
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var requirement = KnowledgeItem.Create(seed.Tenant.Id, seed.Project.Id, $"REQ-{key}", "Order a cake", Classification.Internal,
                RepresentationKind.Text, "requirements.functional", "1.0", seed.Owner.Id);
            var revision = requirement.AddRevision("1.0",
                "{\"description\":\"Order\",\"acceptanceCriteria\":[{\"id\":\"AC-1\",\"statement\":\"A customer gets a confirmation.\"}]}",
                seed.Owner.Id, "Written", null, null, 0);
            var work = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, $"W-{key}", "Build the order page", "Do it", null, null, null, WorkPriority.Normal, seed.Owner.Id);
            db.AddRange(requirement, revision, work);
            await db.SaveChangesAsync();
            requirement.Approve(revision.Id);
            await db.SaveChangesAsync();
            var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
            await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, requirement.Id, seed.RootId, 0);
            await design.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, work.Id, requirement.Id, revision.Id);
            requirementId = requirement.Id.Value;
        }

        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        using var builder = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var other = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.ExecutorB.Id.Value);
        var id = 1;
        Task<JsonElement> Tool(HttpClient client, string name, object args) => CallAsync(client, url, id++, McpMethods.CallTool, new { name, arguments = args });
        object Result(string criterion = "AC-1", bool succeeded = true, int failed = 0, string checkedWords = "I ordered a cake for Friday.") => new
        {
            key = $"W-{key}", criterionItemId = requirementId, criterionKey = criterion, succeeded, @checked = checkedWords,
            happened = "A confirmation appeared.", notChecked = "Paying by card.", passed = 3, failed, skipped = 1,
        };

        _ = McpJson.Payload(await Tool(builder, "claim_next_ready_work_item", WithEstimate(new { })));
        var recorded = McpJson.Payload(await Tool(builder, "record_test_result", Result()));
        Assert.Equal("Unreviewed", recorded.GetProperty("reviewState").GetString());
        Assert.StartsWith("AC-1: A customer gets", recorded.GetProperty("criterion").GetString(), StringComparison.Ordinal);

        // Somebody else's work, a criterion that is not there, a result that contradicts itself, and empty words are refused.
        Assert.True((await Tool(other, "record_test_result", Result())).TryGetProperty("error", out _));
        Assert.True((await Tool(builder, "record_test_result", Result("AC-9"))).TryGetProperty("error", out _));
        Assert.True((await Tool(builder, "record_test_result", Result(failed: 1))).TryGetProperty("error", out _));
        Assert.True((await Tool(builder, "record_test_result", Result(checkedWords: " "))).TryGetProperty("error", out _));

        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var listed = await owner.GetFromJsonAsync<JsonElement>($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/evidence");
        var one = Assert.Single(listed.EnumerateArray());
        Assert.Equal("I ordered a cake for Friday.", one.GetProperty("testResult").GetProperty("checked").GetString());
        Assert.Equal("Paying by card.", one.GetProperty("testResult").GetProperty("notChecked").GetString());

        var review = await builder.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/evidence/{one.GetProperty("id").GetGuid()}/review", new { state = "Accepted", reviewer = seed.Executor.Id.Value });
        Assert.False(review.IsSuccessStatusCode);

        var tools = (await CallAsync(builder, url, id++, McpMethods.ListTools, new { })).GetProperty("result").GetProperty("tools").EnumerateArray()
            .ToDictionary(tool => tool.GetProperty("name").GetString()!, tool => tool.GetProperty("description").GetString()!);
        Assert.Contains(McpServer.ProofRule, tools["record_test_result"], StringComparison.Ordinal);
        var init = await CallAsync(builder, url, id++, McpMethods.Initialize, null);
        Assert.Contains(McpServer.ProofRule, McpJson.Result(init).GetProperty("instructions").GetString(), StringComparison.Ordinal);
    }

    private async Task<Seed> SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var tenant = Tenant.Create($"Cases {Guid.NewGuid():N}");
        var owner = Principal.Create(tenant.Id, $"owner-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var planner = Principal.Create(tenant.Id, $"planner-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
        var executor = Principal.Create(tenant.Id, $"executor-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
        var executorB = Principal.Create(tenant.Id, $"executor-b-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
        var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
        var project = Project.Create(tenant.Id, "App", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        db.AddRange(tenant, owner, planner, executor, executorB, profile, project);
        db.AddRange(
            ProjectMembership.Grant(tenant.Id, project.Id, owner.Id, ProjectRole.Owner),
            ProjectMembership.Grant(tenant.Id, project.Id, planner.Id, ProjectRole.Member),
            ProjectMembership.Grant(tenant.Id, project.Id, executor.Id, ProjectRole.Member),
            ProjectMembership.Grant(tenant.Id, project.Id, executorB.Id, ProjectRole.Member));
        db.Add(AgentCredential.Issue(tenant.Id, planner.Id, "test", "hashed-planner", null));
        db.Add(AgentCredential.Issue(tenant.Id, executor.Id, "test", "hashed-executor", null));
        db.Add(AgentCredential.Issue(tenant.Id, executorB.Id, "test", "hashed-executor-b", null));

        foreach (var capability in new[] { AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge })
            db.Add(Approved(tenant.Id, project.Id, planner.Id, owner.Id, capability));
        foreach (var agentId in new[] { executor.Id, executorB.Id })
        {
            db.Add(Approved(tenant.Id, project.Id, agentId, owner.Id, AgentCapability.ExecuteWorkflow));
            db.Add(Approved(tenant.Id, project.Id, agentId, owner.Id, AgentCapability.ReadKnowledge));
        }

        var root = KnowledgeItem.Create(tenant.Id, project.Id, $"idea-{Guid.NewGuid():N}", "idea", Classification.Internal,
            RepresentationKind.Text, "doc.note", "1.0", owner.Id);
        var rootRevision = root.AddRevision("1.0", "{\"summary\":\"Plan\"}", owner.Id, "Initial idea", null, null, 0);
        db.AddRange(root, rootRevision);
        await db.SaveChangesAsync();
        root.Approve(rootRevision.Id);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<PlanDesignService>()
            .AttachAsync(tenant.Id, project.Id, owner.Id, root.Id, null, 0);

        return new Seed(tenant, project, owner, planner, executor, executorB, rootRevision) { RootId = root.Id };
    }

    private static AgentGrant Approved(
        TenantId tenantId, ProjectId projectId, PrincipalId agentId, PrincipalId ownerId, AgentCapability capability)
    {
        var grant = AgentGrant.Propose(tenantId, projectId, agentId, capability, null, Classification.Internal);
        grant.Approve(ownerId);
        return grant;
    }

    private sealed record Seed(
        Tenant Tenant,
        Project Project,
        Principal Owner,
        Principal Planner,
        Principal Executor,
        Principal ExecutorB,
        KnowledgeRevision RootRevision)
    {
        public KnowledgeItemId RootId { get; init; } = null!;
    }
}
