using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Knowledge.V1;
using DevWeave.Contracts.Planning.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using DevWeave.Domain.Schema.Templates;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

public sealed class PlanImportIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private readonly IdentityTestFactory _factory;

    public PlanImportIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
    }

    [Fact]
    public async Task Planning_agent_proposes_initial_plan_and_owner_materializes_it()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agentClient = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        var bundle = MinimalPlan($"import-{Guid.NewGuid():N}");
        using var propose = await agentClient.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 1, McpMethods.CallTool,
            new { name = "propose_initial_plan", arguments = bundle }));
        Assert.Equal(HttpStatusCode.OK, propose.StatusCode);
        using var proposeDoc = await propose.Content.ReadFromJsonAsync<JsonDocument>();
        var proposalId = McpJson.Payload(proposeDoc!.RootElement).GetProperty("id").GetGuid();

        using var ownerClient = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var basePath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals";
        using var listed = await ownerClient.GetAsync($"{basePath}/");
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        using var listDoc = await listed.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Contains(listDoc!.RootElement.EnumerateArray(), row => row.GetProperty("id").GetGuid() == proposalId);

        using var approve = await ownerClient.PostAsJsonAsync($"{basePath}/{proposalId}/approve",
            new DecideInitialPlanProposalRequest("Looks good"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        using var approved = await approve.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal("Approved", approved!.RootElement.GetProperty("status").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.Equal(2, await db.KnowledgeItems.CountAsync(i => i.TenantId == seed.Tenant.Id && i.ProjectId == seed.Project.Id));
        Assert.Equal(2, await db.PlanOutlineNodes.CountAsync(n => n.TenantId == seed.Tenant.Id && n.ProjectId == seed.Project.Id));
        Assert.Equal(1, await db.WorkItems.CountAsync(w => w.TenantId == seed.Tenant.Id && w.ProjectId == seed.Project.Id));
        Assert.Equal(1, await db.CodebaseTargets.CountAsync(t => t.TenantId == seed.Tenant.Id && t.ProjectId == seed.Project.Id));
        var target = await db.CodebaseTargets.SingleAsync(t => t.TenantId == seed.Tenant.Id && t.ProjectId == seed.Project.Id);
        Assert.Equal("github", target.Provider);
        Assert.Equal("acme/checkout", target.RepositoryId);
        Assert.Equal("main", target.TargetBranch);
    }

    [Fact]
    public async Task A_plan_that_names_a_retired_repository_can_be_approved_and_does_not_bring_it_back()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        var payload = JsonSerializer.SerializeToElement(MinimalPlan($"import-{Guid.NewGuid():N}"));
        var named = payload.GetProperty("codebaseTargets")[0];
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var pointer = CodebaseTarget.Register(seed.Tenant.Id, seed.Project.Id, "github", "acme/checkout",
                named.GetProperty("targetBranch").GetString()!, named.GetProperty("baseCommitSha").GetString()!.ToLowerInvariant());
            pointer.Retire(seed.Owner.Id);
            db.Add(pointer);
            await db.SaveChangesAsync();
        }

        using var agentClient = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var propose = await agentClient.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc",
            new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name = "propose_initial_plan", arguments = payload }));
        using var proposed = await propose.Content.ReadFromJsonAsync<JsonDocument>();
        var proposalId = McpJson.Payload(proposed!.RootElement).GetProperty("id").GetGuid();

        using var ownerClient = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var approve = await ownerClient.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}/approve", new DecideInitialPlanProposalRequest("Looks good"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        using var approved = await approve.Content.ReadFromJsonAsync<JsonDocument>();
        // The owner sees that the repository was left out.
        Assert.Equal($"codebase:{named.GetProperty("ref").GetString()}", Assert.Single(approved!.RootElement.GetProperty("declinedRefs").EnumerateArray()).GetString());

        using var check = _factory.Services.CreateScope();
        var after = check.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.True((await after.CodebaseTargets.SingleAsync(row => row.ProjectId == seed.Project.Id)).IsRetired);
        Assert.Equal(2, await after.KnowledgeItems.CountAsync(row => row.ProjectId == seed.Project.Id));
    }

    [Fact]
    public async Task A_repository_in_an_agents_plan_waits_for_the_owner_where_the_project_says_so()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            db.Add(SourceControlPolicy.Next(seed.Tenant.Id, seed.Project.Id, null,
                new Dictionary<AgentControl, ControlMode> { [AgentControl.AgentPointers] = ControlMode.Enforce }, seed.Owner.Id, "We choose the repositories."));
            await db.SaveChangesAsync();
        }

        using var agentClient = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var propose = await agentClient.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc",
            new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name = "propose_initial_plan", arguments = MinimalPlan($"import-{Guid.NewGuid():N}") }));
        using var proposed = await propose.Content.ReadFromJsonAsync<JsonDocument>();
        var proposalId = McpJson.Payload(proposed!.RootElement).GetProperty("id").GetGuid();
        using var ownerClient = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var approve = await ownerClient.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}/approve", new DecideInitialPlanProposalRequest("Looks good"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        // Approving the plan is not accepting its repository: that is decided on Source control.
        using var check = _factory.Services.CreateScope();
        var pointer = await check.ServiceProvider.GetRequiredService<DevWeaveDbContext>().CodebaseTargets.SingleAsync(row => row.ProjectId == seed.Project.Id);
        Assert.Equal((CodebaseTargetState.Proposed, false, seed.Planner.Id), (pointer.State, pointer.IsPrimary, pointer.AddedByAgent));
    }

    [Fact]
    public async Task Approval_attaches_a_nested_outline_parents_before_children()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var suffix = Guid.NewGuid().ToString("N")[..8];

        // "delivery" sits at position 1 under the root and has a position-0 child of its own. Ordering every
        // non-root node by position across all depths attached "faq" before "delivery" and approval failed with
        // "Parent is not in this project's outline." Children are also listed before their parents here.
        var outline = new (string Item, string? Parent, int Position)[]
        {
            ("faq", "delivery", 0),
            ("returns", "delivery", 1),
            ("delivery", "shop", 1),
            ("card", "pay", 0),
            ("pay", "shop", 0),
            ("shop", null, 0),
        };
        using var proposed = await CallToolAsync(agent, McpUrl(seed), 1, new
        {
            name = "propose_initial_plan",
            arguments = Core(
                $"nested-{suffix}",
                outline.Select(n => Note(n.Item, key: $"{n.Item}-{suffix}")).ToArray(),
                outline.Select(n => (object)new { itemRef = n.Item, parentRef = n.Parent, position = n.Position }).ToArray(),
                relations: new object[]
                {
                    new { sourceRef = "faq", targetRef = "pay", relationTypeCode = "references" },
                }),
        });
        var proposalId = McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid();

        await ApproveImportAsync(seed, proposalId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var refsById = (await db.KnowledgeItems.Where(i => i.ProjectId == seed.Project.Id).ToListAsync())
            .ToDictionary(i => i.Id, i => i.Key[..^(suffix.Length + 1)]);
        var nodes = await db.PlanOutlineNodes.Where(n => n.ProjectId == seed.Project.Id).ToListAsync();
        var attached = nodes
            .Select(n => (Item: refsById[n.ItemId], Parent: n.ParentItemId is null ? null : refsById[n.ParentItemId], n.Position))
            .OrderBy(n => n.Item, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(outline.OrderBy(n => n.Item, StringComparer.Ordinal).ToArray(), attached);
        Assert.All(nodes, n => Assert.Equal("shop", refsById[n.RootItemId]));
        Assert.Equal(1, await db.Relationships.CountAsync(r => r.ProjectId == seed.Project.Id));
    }

    [Fact]
    public async Task Execution_agent_cannot_propose_initial_plan_and_planning_agent_cannot_request_assignment()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        using var blockedPropose = await executor.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 1, McpMethods.CallTool,
            new { name = "propose_initial_plan", arguments = MinimalPlan($"x-{Guid.NewGuid():N}") }));
        using var blockedProposeDoc = await blockedPropose.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(-32003, blockedProposeDoc!.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var blockedLease = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 2, McpMethods.CallTool,
            new
            {
                name = "request_assignment",
                arguments = new
                {
                    workPackageId = Guid.NewGuid(),
                    resourceScope = "src/",
                    expiresAt = DateTimeOffset.UtcNow.AddHours(1),
                    idempotencyKey = "lease-1",
                },
            }));
        using var blockedLeaseDoc = await blockedLease.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(-32003, blockedLeaseDoc!.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var listPlanner = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 3, McpMethods.ListTools, new { }));
        using var listPlannerDoc = await listPlanner.Content.ReadFromJsonAsync<JsonDocument>();
        var plannerTools = listPlannerDoc!.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToHashSet();
        Assert.Contains("propose_initial_plan", plannerTools);
        Assert.Contains("list_work_items", plannerTools);
        Assert.Contains("report_work_item", plannerTools);
        Assert.Contains("update_work_item_plan_state", plannerTools);
        Assert.DoesNotContain("request_assignment", plannerTools);

        using var listExecutor = await executor.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 4, McpMethods.ListTools, new { }));
        using var listExecutorDoc = await listExecutor.Content.ReadFromJsonAsync<JsonDocument>();
        var executorTools = listExecutorDoc!.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToHashSet();
        Assert.Contains("request_assignment", executorTools);
        Assert.DoesNotContain("propose_initial_plan", executorTools);
        // An execution agent reports the work it holds (the handler refuses anything else), so it sees the tool.
        Assert.Contains("report_work_item", executorTools);
        Assert.DoesNotContain("update_work_item_plan_state", executorTools);
    }

    [Fact]
    public async Task Propose_initial_plan_tool_describes_import_procedure()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        using var listPlanner = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 1, McpMethods.ListTools, new { }));
        using var listPlannerDoc = await listPlanner.Content.ReadFromJsonAsync<JsonDocument>();
        var propose = listPlannerDoc!.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == "propose_initial_plan");
        var description = propose.GetProperty("description").GetString();
        Assert.Contains("list_schemas", description, StringComparison.Ordinal);
        Assert.Contains("Plan import", description, StringComparison.Ordinal);
        Assert.Contains("send_project_message", description, StringComparison.Ordinal);
        Assert.Contains("parentRef", description, StringComparison.Ordinal);
        Assert.Contains("there is no Done", description, StringComparison.Ordinal);
        Assert.Contains("work.completion_estimate", description, StringComparison.Ordinal);
        Assert.Contains("requireEmptyProject", description, StringComparison.Ordinal);
        Assert.Contains("existing knowledge key", description, StringComparison.Ordinal);
        Assert.Contains("one outline root", description, StringComparison.Ordinal);
        Assert.Contains("previous revision", description, StringComparison.Ordinal);

        var knowledgeRequired = propose.GetProperty("inputSchema").GetProperty("properties")
            .GetProperty("knowledge").GetProperty("items").GetProperty("required")
            .EnumerateArray().Select(v => v.GetString()).ToHashSet();
        Assert.Contains("ref", knowledgeRequired);
        Assert.Contains("typeId", knowledgeRequired);
        Assert.Contains("schemaVersion", knowledgeRequired);
        Assert.Contains("content", knowledgeRequired);

        var schemasTool = listPlannerDoc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == "list_schemas");
        Assert.Contains("propose_initial_plan", schemasTool.GetProperty("description").GetString(), StringComparison.Ordinal);

        using var listExecutor = await executor.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 2, McpMethods.ListTools, new { }));
        using var listExecutorDoc = await listExecutor.Content.ReadFromJsonAsync<JsonDocument>();
        var send = listExecutorDoc!.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == "send_project_message");
        Assert.Contains("propose_initial_plan", send.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("Does not create Knowledge", send.GetProperty("description").GetString(), StringComparison.Ordinal);

        var reportTool = listPlannerDoc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == "report_work_item");
        Assert.Contains("WriteKnowledge", reportTool.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("verify", reportTool.GetProperty("description").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("existing build", reportTool.GetProperty("description").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("done", reportTool.GetProperty("description").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-32009", reportTool.GetProperty("inputSchema").GetProperty("properties")
            .GetProperty("expectedVersion").GetProperty("description").GetString(), StringComparison.Ordinal);

        var metricsTool = listPlannerDoc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == "get_project_metrics");
        Assert.Contains("work.completion_estimate", metricsTool.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("evidence_backed_completion", metricsTool.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Planning_agent_updates_imported_work_item_status()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var ownerClient = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        var bundle = MinimalPlan($"work-status-{Guid.NewGuid():N}");
        using var propose = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 1, McpMethods.CallTool,
            new { name = "propose_initial_plan", arguments = bundle }));
        using var proposeDoc = await propose.Content.ReadFromJsonAsync<JsonDocument>();
        var proposalId = McpJson.Payload(proposeDoc!.RootElement).GetProperty("id").GetGuid();

        var basePath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals";
        using var approve = await ownerClient.PostAsJsonAsync($"{basePath}/{proposalId}/approve",
            new DecideInitialPlanProposalRequest("Looks good"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        using var listed = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 2, McpMethods.CallTool,
            new { name = "list_work_items", arguments = new { } }));
        using var listedDoc = await listed.Content.ReadFromJsonAsync<JsonDocument>();
        var workItems = McpJson.Payload(listedDoc!.RootElement).GetProperty("workItems");
        Assert.Equal(1, workItems.GetArrayLength());
        var item = workItems[0];
        Assert.Equal("Planned", item.GetProperty("plannedState").GetString());
        Assert.Equal("NotStarted", item.GetProperty("reportedState").GetString());
        Assert.Equal("Unverified", item.GetProperty("verificationState").GetString());
        Assert.Equal("Pending", item.GetProperty("approvalState").GetString());
        var key = item.GetProperty("key").GetString()!;

        using var illegalPlan = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 3, McpMethods.CallTool,
            new
            {
                name = "update_work_item_plan_state",
                arguments = new { key, state = "InProgress", reason = "Skip ready" },
            }));
        using var illegalPlanDoc = await illegalPlan.Content.ReadFromJsonAsync<JsonDocument>();
        // How far the work is, the agent says with report_work_item. The plan itself is a person's.
        Assert.Equal(-32003, illegalPlanDoc!.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var ready = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 4, McpMethods.CallTool,
            new
            {
                name = "update_work_item_plan_state",
                arguments = new { key, state = "Ready", reason = "Backlog triaged" },
            }));
        using var readyDoc = await ready.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal("Ready", McpJson.Payload(readyDoc!.RootElement).GetProperty("item").GetProperty("plannedState").GetString());

        using var done = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 5, McpMethods.CallTool,
            new
            {
                name = "report_work_item",
                arguments = new { key, state = "done", reason = "Auth delivered in the demo app" },
            }));
        using var doneDoc = await done.Content.ReadFromJsonAsync<JsonDocument>();
        var reported = McpJson.Payload(doneDoc!.RootElement);
        Assert.Equal("Completed", reported.GetProperty("item").GetProperty("reportedState").GetString());
        Assert.Equal("Unverified", reported.GetProperty("item").GetProperty("verificationState").GetString());
        Assert.Equal("Pending", reported.GetProperty("item").GetProperty("approvalState").GetString());

        using var reopen = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 6, McpMethods.CallTool,
            new
            {
                name = "report_work_item",
                arguments = new { key, state = "not-done", reason = "Reopened after review notes" },
            }));
        using var reopenDoc = await reopen.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal("InProgress", McpJson.Payload(reopenDoc!.RootElement).GetProperty("item").GetProperty("reportedState").GetString());

        using var blockedExecutor = await executor.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 7, McpMethods.CallTool,
            new
            {
                name = "report_work_item",
                arguments = new { key, state = "Completed", reason = "Executor claim" },
            }));
        using var blockedExecutorDoc = await blockedExecutor.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(-32003, blockedExecutorDoc!.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var verifyMissing = await planner.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 8, McpMethods.CallTool,
            new { name = "verify_work_item", arguments = new { key, reason = "Nope" } }));
        using var verifyMissingDoc = await verifyMissing.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(-32601, verifyMissingDoc!.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Planning_agent_registers_and_lists_git_codebase_targets_without_source()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var mcpUrl = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        var restUrl = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination/codebase-targets";

        using var registered = await planner.PostAsJsonAsync(mcpUrl, new JsonRpcRequest("2.0", 1, McpMethods.CallTool,
            new
            {
                name = "register_codebase_target",
                arguments = new
                {
                    provider = "github",
                    repositoryId = "https://github.com/acme/checkout.git",
                    targetBranch = "main",
                    baseCommitSha = "Abc1234",
                },
            }));
        using var registeredDoc = await registered.Content.ReadFromJsonAsync<JsonDocument>();
        var target = McpJson.Payload(registeredDoc!.RootElement);
        Assert.Equal("github", target.GetProperty("provider").GetString());
        Assert.Equal("acme/checkout", target.GetProperty("repositoryId").GetString());
        Assert.Equal("abc1234", target.GetProperty("baseCommitSha").GetString());
        Assert.Equal("https://github.com/acme/checkout", target.GetProperty("browseUrl").GetString());
        Assert.DoesNotContain("class ", target.GetRawText(), StringComparison.Ordinal);

        using var again = await planner.PostAsJsonAsync(mcpUrl, new JsonRpcRequest("2.0", 2, McpMethods.CallTool,
            new
            {
                name = "register_codebase_target",
                arguments = new
                {
                    provider = "github",
                    repositoryId = "acme/checkout",
                    targetBranch = "main",
                    baseCommitSha = "abc1234",
                },
            }));
        using var againDoc = await again.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(target.GetProperty("id").GetGuid(), McpJson.Payload(againDoc!.RootElement).GetProperty("id").GetGuid());

        using var listed = await executor.PostAsJsonAsync(mcpUrl, new JsonRpcRequest("2.0", 3, McpMethods.CallTool,
            new { name = "list_codebase_targets", arguments = new { } }));
        using var listedDoc = await listed.Content.ReadFromJsonAsync<JsonDocument>();
        McpJson.AssertCallToolResult(listedDoc!.RootElement);
        Assert.Contains(
            McpJson.Payload(listedDoc.RootElement).GetProperty("codebaseTargets").EnumerateArray(),
            row => row.GetProperty("repositoryId").GetString() == "acme/checkout");

        using var rest = await owner.GetAsync(restUrl);
        Assert.Equal(HttpStatusCode.OK, rest.StatusCode);
        using var restDoc = await rest.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Contains(
            restDoc!.RootElement.EnumerateArray(),
            row => row.GetProperty("canonicalRef").GetString() == "github:acme/checkout@main#abc1234");

        using var blocked = await executor.PostAsJsonAsync(mcpUrl, new JsonRpcRequest("2.0", 4, McpMethods.CallTool,
            new
            {
                name = "register_codebase_target",
                arguments = new
                {
                    provider = "github",
                    repositoryId = "acme/other",
                    targetBranch = "main",
                    baseCommitSha = "def5678",
                },
            }));
        using var blockedDoc = await blocked.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(-32003, blockedDoc!.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task MCP_discovery_lists_schemas_relations_and_channels_with_role_enforcement()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        Guid channelId;
        var relationCode = $"supports-{Guid.NewGuid():N}";
        using (var setup = _factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var channel = CoordinationChannel.Open(
                seed.Tenant.Id, seed.Project.Id, "Campaign", "Internal");
            var relationType = RelationType.Create(relationCode, "Supports");
            db.AddRange(channel, relationType);
            await db.SaveChangesAsync();
            channelId = channel.Id.Value;
        }

        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var mcpUrl = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

        async Task<JsonElement> CallAsync(HttpClient client, int id, string method, object? parameters = null)
        {
            using var response = await client.PostAsJsonAsync(
                mcpUrl, new JsonRpcRequest("2.0", id, method, parameters));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await response.Content.ReadFromJsonAsync<JsonDocument>();
            return document!.RootElement.Clone();
        }

        // The design catalogue is published as MCP resources: the overview, the relations and one template per canonical type.
        var resources = await CallAsync(planner, 1, McpMethods.ListResources, new { });
        var resourceUris = resources.GetProperty("result").GetProperty("resources").EnumerateArray()
            .Select(resource => resource.GetProperty("uri").GetString()).ToArray();
        Assert.Contains("devweave://catalogue", resourceUris);
        Assert.Contains("devweave://templates/requirements.functional", resourceUris);
        Assert.Contains("devweave://relations", resourceUris);
        Assert.Equal(2 + KnowledgeTemplates.All.Count, resourceUris.Length);
        Assert.Equal("public", resources.GetProperty("result").GetProperty("cacheScope").GetString());
        Assert.Equal("complete", resources.GetProperty("result").GetProperty("resultType").GetString());
        Assert.Equal(0, resources.GetProperty("result").GetProperty("ttlMs").GetInt32());

        var templateResource = await CallAsync(planner, 11, McpMethods.ReadResource, new { uri = "devweave://templates/requirements.functional" });
        var templateContent = templateResource.GetProperty("result").GetProperty("contents")[0];
        Assert.Equal("application/json", templateContent.GetProperty("mimeType").GetString());
        using (var template = JsonDocument.Parse(templateContent.GetProperty("text").GetString()!))
        {
            Assert.Equal("requirements.functional", template.RootElement.GetProperty("typeId").GetString());
            Assert.Contains(template.RootElement.GetProperty("fields").EnumerateArray(),
                field => field.GetProperty("name").GetString() == "acceptanceCriteria");
        }
        var catalogueResource = await CallAsync(planner, 12, McpMethods.ReadResource, new { uri = "devweave://catalogue" });
        using (var catalogue = JsonDocument.Parse(catalogueResource.GetProperty("result").GetProperty("contents")[0].GetProperty("text").GetString()!))
            Assert.Equal(KnowledgeTemplates.All.Count, catalogue.RootElement.GetProperty("types").GetArrayLength());

        // The relations, with their meaning and the types people see; those kept for existing designs are left out.
        var relationsResource = await CallAsync(planner, 16, McpMethods.ReadResource, new { uri = "devweave://relations" });
        using (var relations = JsonDocument.Parse(relationsResource.GetProperty("result").GetProperty("contents")[0].GetProperty("text").GetString()!))
        {
            var listed = relations.RootElement.GetProperty("relations").EnumerateArray().ToDictionary(relation => relation.GetProperty("code").GetString()!);
            Assert.Equal(RelationCatalogue.All.Where(relation => relation.Offered).Select(relation => relation.Code), listed.Keys);
            Assert.Equal("is verified by", listed["verifies"].GetProperty("inversePhrase").GetString());
            Assert.Equal(["verification.test-case"], listed["verifies"].GetProperty("from").EnumerateArray().Select(type => type.GetString()));
            Assert.True(listed["refines"].GetProperty("withinFamily").GetBoolean());
        }

        // Prompts describe an application, or write or review one item from its template.
        var prompts = await CallAsync(planner, 2, McpMethods.ListPrompts, new { });
        Assert.Equal(
            ["describe_application", "draft_knowledge_item", "review_knowledge_item"],
            prompts.GetProperty("result").GetProperty("prompts").EnumerateArray().Select(prompt => prompt.GetProperty("name").GetString()));
        Assert.Equal("complete", prompts.GetProperty("result").GetProperty("resultType").GetString());
        var describe = await CallAsync(planner, 17, McpMethods.GetPrompt, new { name = "describe_application", arguments = new { idea = "A shop that sells custom cakes online" } });
        var describeText = describe.GetProperty("result").GetProperty("messages")[0].GetProperty("content").GetProperty("text").GetString()!;
        Assert.Contains("A shop that sells custom cakes online", describeText);
        Assert.All(KnowledgeTemplates.All, template => Assert.Contains($"({template.TypeId}, ", describeText));
        Assert.All(RelationCatalogue.All.Where(relation => relation.Offered), relation => Assert.Contains($"{relation.Code} - ", describeText));
        Assert.DoesNotContain("approved_by", describeText);
        Assert.Contains("propose_initial_plan", describeText);
        var draft = await CallAsync(planner, 13, McpMethods.GetPrompt, new
        {
            name = "draft_knowledge_item",
            arguments = new { typeId = "requirements.functional", idea = "Customers can order a custom cake online" },
        });
        var draftText = draft.GetProperty("result").GetProperty("messages")[0].GetProperty("content").GetProperty("text").GetString()!;
        Assert.Contains("Customers can order a custom cake online", draftText);
        Assert.Contains("acceptanceCriteria*", draftText);
        Assert.Contains("Ready to decide when:", draftText);
        Assert.Contains("is satisfied by", draftText);
        Assert.Contains("schemaVersion 1.1", draftText);
        var review = await CallAsync(planner, 14, McpMethods.GetPrompt, new
        {
            name = "review_knowledge_item",
            arguments = new { typeId = "requirements.functional", content = "{\"description\":\"x\"}" },
        });
        Assert.Contains("Ready to build when:", review.GetProperty("result").GetProperty("messages")[0].GetProperty("content").GetProperty("text").GetString());
        var missingArgument = await CallAsync(planner, 15, McpMethods.GetPrompt, new { name = "draft_knowledge_item", arguments = new { typeId = "requirements.functional" } });
        Assert.Equal(-32602, missingArgument.GetProperty("error").GetProperty("code").GetInt32());

        var missingResource = await CallAsync(
            planner, 3, McpMethods.ReadResource, new { uri = "devweave://missing" });
        Assert.Equal(-32004, missingResource.GetProperty("error").GetProperty("code").GetInt32());
        var missingPrompt = await CallAsync(
            planner, 4, McpMethods.GetPrompt, new { name = "missing" });
        Assert.Equal(-32004, missingPrompt.GetProperty("error").GetProperty("code").GetInt32());

        var schemas = await CallAsync(planner, 5, McpMethods.CallTool,
            new { name = "list_schemas", arguments = new { } });
        McpJson.AssertCallToolResult(schemas);
        Assert.Contains(
            McpJson.Payload(schemas).GetProperty("schemas").EnumerateArray(),
            schema => schema.GetProperty("typeId").GetString() == "doc.note" &&
                      schema.GetProperty("schemaVersion").GetString() == "1.0");

        var relationTypes = await CallAsync(planner, 6, McpMethods.CallTool,
            new { name = "list_relation_types", arguments = new { } });
        McpJson.AssertCallToolResult(relationTypes);
        Assert.Contains(
            McpJson.Payload(relationTypes).GetProperty("relationTypes").EnumerateArray(),
            relation => relation.GetProperty("code").GetString() == relationCode);

        var channels = await CallAsync(executor, 7, McpMethods.CallTool,
            new { name = "list_channels", arguments = new { } });
        McpJson.AssertCallToolResult(channels);
        Assert.Equal(JsonValueKind.Object, channels.GetProperty("result").ValueKind);
        Assert.Contains(
            channels.GetProperty("result").GetProperty("channels").EnumerateArray(),
            channel => channel.GetProperty("id").GetGuid() == channelId);
        Assert.Contains(
            McpJson.Payload(channels).GetProperty("channels").EnumerateArray(),
            channel => channel.GetProperty("id").GetGuid() == channelId);

        var messages = await CallAsync(executor, 8, McpMethods.CallTool,
            new { name = "list_messages", arguments = new { channelId, afterSequence = 0, limit = 10 } });
        McpJson.AssertCallToolResult(messages);
        Assert.Equal(JsonValueKind.Array, McpJson.Payload(messages).GetProperty("messages").ValueKind);

        var refused = await CallAsync(planner, 9, McpMethods.CallTool,
            new { name = "list_channels", arguments = new { } });
        Assert.Equal(-32003, refused.GetProperty("error").GetProperty("code").GetInt32());

        var restPath =
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination/channels";
        using var executorRest = await executor.GetAsync(restPath);
        Assert.Equal(HttpStatusCode.OK, executorRest.StatusCode);
        using var plannerRest = await planner.GetAsync(restPath);
        Assert.Equal(HttpStatusCode.Forbidden, plannerRest.StatusCode);
    }

    [Fact]
    public async Task Planning_agent_submits_knowledge_relation_milestone_and_work_for_owner_approval()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var due = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        const string decision = """{"context":"Checkout","decision":"Use the ledger"}""";
        const string requirement = """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}""";

        using var proposed = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(suffix, due, decision, requirement),
        });
        var proposal = McpJson.Payload(proposed.RootElement);
        var proposalId = proposal.GetProperty("id").GetGuid();
        Assert.Equal("Proposed", proposal.GetProperty("status").GetString());

        using (var before = _factory.Services.CreateScope())
        {
            var db = before.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            Assert.Equal(0, await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
        }

        await ApproveImportAsync(seed, proposalId);

        using var after = _factory.Services.CreateScope();
        var saved = after.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var items = await saved.KnowledgeItems.Where(item => item.ProjectId == seed.Project.Id).ToListAsync();
        var decisionItem = Assert.Single(items, item => item.Key == $"ADR-{suffix}");
        var requirementItem = Assert.Single(items, item => item.Key == $"FR-{suffix}");
        Assert.Equal("architecture.decision", decisionItem.TypeId);
        Assert.Equal("requirements.functional", requirementItem.TypeId);
        Assert.Equal("Checkout decision", decisionItem.Title);
        Assert.Equal("Checkout", requirementItem.Title);

        var revisions = await saved.KnowledgeRevisions.Where(revision => revision.TenantId == seed.Tenant.Id).ToListAsync();
        Assert.Contains("Use the ledger", Assert.Single(revisions, revision => revision.Id == decisionItem.CurrentRevisionId).Content, StringComparison.Ordinal);
        Assert.Contains("AC-1", Assert.Single(revisions, revision => revision.Id == requirementItem.CurrentRevisionId).Content, StringComparison.Ordinal);

        var nodes = await saved.PlanOutlineNodes.Where(node => node.ProjectId == seed.Project.Id).ToListAsync();
        Assert.Null(Assert.Single(nodes, node => node.ItemId == decisionItem.Id).ParentItemId);
        Assert.Equal(decisionItem.Id, Assert.Single(nodes, node => node.ItemId == requirementItem.Id).ParentItemId);

        var edge = Assert.Single(await saved.Relationships.Where(row => row.ProjectId == seed.Project.Id).ToListAsync());
        Assert.Equal(decisionItem.Id, edge.SourceItemId);
        Assert.Equal(requirementItem.Id, edge.TargetItemId);

        var milestone = Assert.Single(await saved.Milestones.Where(row => row.ProjectId == seed.Project.Id).ToListAsync());
        Assert.Equal($"M-{suffix}", milestone.Key);
        Assert.Equal("Checkout release", milestone.Title);
        Assert.Equal(due, milestone.DueAt);

        var work = await saved.WorkItems.Where(row => row.ProjectId == seed.Project.Id).ToListAsync();
        var first = Assert.Single(work, row => row.Key == $"W1-{suffix}");
        var second = Assert.Single(work, row => row.Key == $"W2-{suffix}");
        Assert.Equal(milestone.Id, first.MilestoneId);
        Assert.Null(second.MilestoneId);
        Assert.Equal(WorkPriority.High, first.Priority);
        var dependency = Assert.Single(await saved.WorkItemDependencies.Where(row => row.ProjectId == seed.Project.Id).ToListAsync());
        Assert.Equal(second.Id, dependency.WorkItemId);
        Assert.Equal(first.Id, dependency.DependsOnId);

        using var outline = await CallToolAsync(agent, url, 2, new { name = "read_plan_outline", arguments = new { } });
        var link = Assert.Single(McpJson.Payload(outline.RootElement).GetProperty("links").EnumerateArray());
        Assert.Equal(first.Id.Value, link.GetProperty("workItemId").GetGuid());
        Assert.Equal(requirementItem.Id.Value, link.GetProperty("knowledgeItemId").GetGuid());
        Assert.Equal(requirementItem.CurrentRevisionId!.Value, link.GetProperty("revisionId").GetGuid());
    }

    [Fact]
    public async Task Owner_approves_only_selected_items_and_the_rest_are_declined()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var due = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        using var proposed = await CallToolAsync(agent, McpUrl(seed), 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(suffix, due, """{"context":"Checkout","decision":"Use the ledger"}""", """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}"""),
        });
        var proposalId = McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid();

        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var path = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}";

        // Approve the root decision and the first work item only. The child requirement, the dependent work
        // item, the relation between the two knowledge items and the work link are not selected.
        using var approve = await owner.PostAsJsonAsync($"{path}/approve", new DecideInitialPlanProposalRequest(
            "Only the decision and the first work item",
            KnowledgeRefs: new[] { "adr" },
            WorkItemRefs: new[] { "w1" }));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        using var detail = await approve.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal("Approved", detail!.RootElement.GetProperty("status").GetString());
        var declined = detail.RootElement.GetProperty("declinedRefs").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Equal(new[] { "knowledge:req", "work:w2" }, declined.OrderBy(r => r, StringComparer.Ordinal).ToArray());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var items = await db.KnowledgeItems.Where(i => i.ProjectId == seed.Project.Id).ToListAsync();
        Assert.Equal($"ADR-{suffix}", Assert.Single(items).Key);
        Assert.Equal(1, await db.PlanOutlineNodes.CountAsync(n => n.ProjectId == seed.Project.Id));
        Assert.Equal(0, await db.Relationships.CountAsync(r => r.ProjectId == seed.Project.Id));
        Assert.Equal(1, await db.Milestones.CountAsync(m => m.ProjectId == seed.Project.Id));
        var work = await db.WorkItems.Where(w => w.ProjectId == seed.Project.Id).ToListAsync();
        Assert.Equal($"W1-{suffix}", Assert.Single(work).Key);
        Assert.Equal(0, await db.WorkItemDependencies.CountAsync(d => d.ProjectId == seed.Project.Id));

        // The proposal is decided once; the declined items are not left pending.
        using var again = await owner.PostAsJsonAsync($"{path}/approve", new DecideInitialPlanProposalRequest(null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Partial_approval_refuses_inconsistent_selections_and_leaves_the_proposal_open()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var due = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        using var proposed = await CallToolAsync(agent, McpUrl(seed), 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(suffix, due, """{"context":"Checkout","decision":"Use the ledger"}""", """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}"""),
        });
        var proposalId = McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid();

        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var path = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}";

        async Task<string> RefusedAsync(DecideInitialPlanProposalRequest request)
        {
            using var response = await owner.PostAsJsonAsync($"{path}/approve", request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        // A child without its outline parent, a work item without its dependency, nothing selected, and an
        // unknown ref are all refused with a message naming the problem.
        Assert.Contains("select the parent too", await RefusedAsync(
            new DecideInitialPlanProposalRequest(null, KnowledgeRefs: new[] { "req" })), StringComparison.Ordinal);
        Assert.Contains("select it too", await RefusedAsync(
            new DecideInitialPlanProposalRequest(null, KnowledgeRefs: new[] { "adr" }, WorkItemRefs: new[] { "w2" })), StringComparison.Ordinal);
        Assert.Contains("at least one knowledge item", await RefusedAsync(
            new DecideInitialPlanProposalRequest(null, KnowledgeRefs: Array.Empty<string>())), StringComparison.Ordinal);
        Assert.Contains("Unknown knowledge ref", await RefusedAsync(
            new DecideInitialPlanProposalRequest(null, KnowledgeRefs: new[] { "nope" })), StringComparison.Ordinal);

        // Nothing was created and the proposal is still open, so the whole bundle can still be approved.
        using (var check = _factory.Services.CreateScope())
        {
            var db = check.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            Assert.Equal(0, await db.KnowledgeItems.CountAsync(i => i.ProjectId == seed.Project.Id));
        }

        using var all = await owner.PostAsJsonAsync($"{path}/approve", new DecideInitialPlanProposalRequest("Everything"));
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        using var detail = await all.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Empty(detail!.RootElement.GetProperty("declinedRefs").EnumerateArray());
    }

    [Fact]
    public async Task A_proposal_comes_back_with_a_breakdown_the_agent_and_the_owner_can_both_see()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var due = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        const string decision = """{"context":"Checkout","decision":"Use the ledger"}""";
        const string requirement = """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}""";

        using var proposed = await CallToolAsync(agent, McpUrl(seed), 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(suffix, due, decision, requirement),
        });
        var response = McpJson.Payload(proposed.RootElement);
        var proposalId = response.GetProperty("id").GetGuid();

        // The planner gets the shape of its own graph straight away: w2 depends on w1, and only w1 is linked to a requirement.
        var breakdown = response.GetProperty("breakdown");
        var metrics = breakdown.GetProperty("metrics");
        Assert.Equal(2, metrics.GetProperty("workItems").GetInt32());
        Assert.Equal(1, metrics.GetProperty("dependencyEdges").GetInt32());
        Assert.Equal(1, metrics.GetProperty("readyAtStart").GetInt32());
        Assert.Equal(2, metrics.GetProperty("longestChain").GetInt32());
        Assert.Equal(1, metrics.GetProperty("requirements").GetInt32());
        Assert.Equal(1, metrics.GetProperty("requirementsCovered").GetInt32());
        Assert.Equal(new[] { "w1", "w2" }, breakdown.GetProperty("criticalPath").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal(1, breakdown.GetProperty("levels").GetProperty("w2").GetInt32());

        var warnings = breakdown.GetProperty("warnings").EnumerateArray().ToList();
        var unlinked = Assert.Single(warnings, w => w.GetProperty("code").GetString() == "work-without-requirement");
        Assert.Equal(new[] { "w2" }, unlinked.GetProperty("refs").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Contains("propose it again", response.GetProperty("advice").GetString(), StringComparison.Ordinal);

        // The owner reviewing the proposal sees the same breakdown next to the payload.
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var detail = await owner.GetAsync(
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var doc = await detail.Content.ReadFromJsonAsync<JsonDocument>();
        var seen = doc!.RootElement.GetProperty("breakdown");
        Assert.Equal(2, seen.GetProperty("metrics").GetProperty("workItems").GetInt32());
        Assert.Contains(seen.GetProperty("warnings").EnumerateArray(), w => w.GetProperty("code").GetString() == "work-without-requirement");
    }

    [Fact]
    public async Task The_propose_tool_tells_planners_how_to_break_requirements_into_a_dependency_graph()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var tools = await agent.PostAsJsonAsync(McpUrl(seed), new JsonRpcRequest("2.0", 1, McpMethods.ListTools, null));
        using var doc = await tools.Content.ReadFromJsonAsync<JsonDocument>();
        var description = doc!.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == "propose_initial_plan")
            .GetProperty("description").GetString()!;

        Assert.Contains("dependsOnRefs", description, StringComparison.Ordinal);
        Assert.Contains("claim_next_ready_work_item", description, StringComparison.Ordinal);
        Assert.Contains("in parallel", description, StringComparison.Ordinal);
        Assert.Contains("workLink from every work item", description, StringComparison.Ordinal);
        Assert.Contains("breakdown", description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Propose_initial_plan_names_the_failing_item_and_path_when_content_is_not_valid()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var outline = new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } };

        foreach (var (id, content, expectedHint) in new[]
        {
            (1, "Plain prose, not JSON.", "JSON-encoded object"),
            // {"type":"object"} accepts any JSON object. A JSON array does not.
            (2, "[]", string.Empty),
        })
        {
            using var document = await CallToolAsync(agent, url, id, new
            {
                name = "propose_initial_plan",
                arguments = Core($"bad-content-{Guid.NewGuid():N}", new[] { Note("root", content: content) }, outline),
            });
            var error = document.RootElement.GetProperty("error");
            Assert.Equal(-32602, error.GetProperty("code").GetInt32());
            Assert.Equal("invalid", error.GetProperty("data").GetProperty("kind").GetString());
            var issues = error.GetProperty("data").GetProperty("issues").EnumerateArray().ToArray();
            Assert.NotEmpty(issues);
            Assert.All(issues, issue => Assert.StartsWith(
                "knowledge[0] (doc.note, ref 'root') content", issue.GetProperty("path").GetString(), StringComparison.Ordinal));
            Assert.Contains("knowledge[0]", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.Contains(expectedHint, string.Join(' ', issues.Select(i => i.GetProperty("message").GetString())), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task List_schemas_exposes_content_schema_and_an_example_that_validates()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);

        using var schemas = await CallToolAsync(agent, url, 1, new { name = "list_schemas", arguments = new { } });
        var note = McpJson.Payload(schemas.RootElement).GetProperty("schemas").EnumerateArray()
            .Single(s => s.GetProperty("typeId").GetString() == "doc.note" && s.GetProperty("schemaVersion").GetString() == "1.0");
        Assert.Equal(JsonValueKind.Object, note.GetProperty("contentSchema").ValueKind);
        var example = note.GetProperty("exampleContent").GetString();
        Assert.False(string.IsNullOrWhiteSpace(example));

        var outline = new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } };
        using var proposed = await CallToolAsync(agent, url, 2, new
        {
            name = "propose_initial_plan",
            arguments = Core($"example-{Guid.NewGuid():N}", new[] { Note("root", content: example!) }, outline),
        });
        Assert.False(proposed.RootElement.TryGetProperty("error", out _), proposed.RootElement.ToString());
    }

    [Fact]
    public async Task Propose_initial_plan_refuses_invalid_design_bundles()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        var inactiveCode = $"retired-{Guid.NewGuid():N}";
        var draftNamespace = $"draft.{Guid.NewGuid():N}";
        using (var setup = _factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var retired = RelationType.Create(inactiveCode, "Retired");
            retired.Deprecate();
            db.Add(retired);
            db.Add(SchemaDefinition.Create(draftNamespace, "1.0", "test", "Draft note", """{"type":"object"}"""));
            await db.SaveChangesAsync();
        }

        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var rootOutline = new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } };
        var pairOutline = new object[]
        {
            new { itemRef = "root", parentRef = (string?)null, position = 0 },
            new { itemRef = "child", parentRef = "root", position = 0 },
        };

        await AssertRefusedAsync(agent, url, 1,
            Core($"unknown-{Guid.NewGuid():N}", new[] { Note("root"), Note("child") }, pairOutline,
                relations: new object[] { new { sourceRef = "root", targetRef = "child", relationTypeCode = $"missing-{Guid.NewGuid():N}" } }),
            -32004, "not-found", "not registered");
        await AssertRefusedAsync(agent, url, 2,
            Core($"inactive-{Guid.NewGuid():N}", new[] { Note("root"), Note("child") }, pairOutline,
                relations: new object[] { new { sourceRef = "root", targetRef = "child", relationTypeCode = inactiveCode } }),
            -32009, "conflict", "not active");
        await AssertRefusedAsync(agent, url, 3,
            Core($"endpoint-{Guid.NewGuid():N}", new[] { Note("root"), Note("child") }, pairOutline,
                relations: new object[] { new { sourceRef = "root", targetRef = "child", relationTypeCode = "satisfies" } }),
            -32602, "invalid", "does not allow");
        await AssertRefusedAsync(agent, url, 4,
            Core($"milestone-{Guid.NewGuid():N}", new[] { Note("root") }, rootOutline,
                workItems: new object[]
                {
                    new { @ref = "w1", key = $"w-{Guid.NewGuid():N}"[..12], title = "Build", description = "Deliver", milestoneRef = "missing", priority = "Normal", dependsOnRefs = Array.Empty<string>() },
                }),
            -32602, "invalid", "milestoneRef");
        await AssertRefusedAsync(agent, url, 5,
            Core($"source-{Guid.NewGuid():N}", new[] { Note("root", representationKind: "SourceCode") }, rootOutline),
            -32602, "invalid", "SourceCode");
        await AssertRefusedAsync(agent, url, 6,
            Core($"ceiling-{Guid.NewGuid():N}", new[] { Note("root", classification: "Restricted") }, rootOutline),
            -32003, "forbidden", "classification ceiling");
        await AssertRefusedAsync(agent, url, 7,
            Core($"draft-{Guid.NewGuid():N}", new[] { Note("root", typeId: draftNamespace) }, rootOutline),
            -32004, "not-found", "No active schema");
        await AssertRefusedAsync(agent, url, 8,
            Core($"shape-{Guid.NewGuid():N}", new[] { Note("root", typeId: "requirements.functional", content: """{"summary":"Checkout"}""") }, rootOutline),
            -32602, "invalid", "JSON Schema");

        using var check = _factory.Services.CreateScope();
        var unchanged = check.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.Equal(0, await unchanged.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
    }

    [Fact]
    public async Task Repeated_plan_import_keeps_one_proposal_and_refuses_a_filled_outline()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var key = $"once-{Guid.NewGuid():N}";
        var bundle = Core(key, new[] { Note("root", content: """{"summary":"Checkout"}""") },
            new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } });
        var changed = Core(key, new[] { Note("root", content: """{"summary":"Billing"}""") },
            new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } });

        using var first = await CallToolAsync(agent, url, 1, new { name = "propose_initial_plan", arguments = bundle });
        var proposalId = McpJson.Payload(first.RootElement).GetProperty("id").GetGuid();
        using var again = await CallToolAsync(agent, url, 2, new { name = "propose_initial_plan", arguments = bundle });
        Assert.Equal(proposalId, McpJson.Payload(again.RootElement).GetProperty("id").GetGuid());
        Assert.Equal("Proposed", McpJson.Payload(again.RootElement).GetProperty("status").GetString());

        await AssertRefusedAsync(agent, url, 3, changed, -32009, "conflict", "different plan payload");
        await ApproveImportAsync(seed, proposalId);
        await AssertRefusedAsync(agent, url, 4, bundle, -32009, "conflict", "decided plan import");
        await AssertRefusedAsync(agent, url, 5,
            Core($"next-{Guid.NewGuid():N}", new[] { Note("root") },
                new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } }),
            -32009, "conflict", "not empty");
    }

    [Fact]
    public async Task Design_discovery_lists_canonical_schema_and_satisfies_endpoints()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        PrincipalId readerId;
        using (var setup = _factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var reader = Principal.Create(seed.Tenant.Id, $"reader-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
            db.Add(reader);
            db.Add(ProjectMembership.Grant(seed.Tenant.Id, seed.Project.Id, reader.Id, ProjectRole.Member));
            db.Add(AgentCredential.Issue(seed.Tenant.Id, reader.Id, "test", "hashed-reader", null));
            var grant = AgentGrant.Propose(seed.Tenant.Id, seed.Project.Id, reader.Id, AgentCapability.ReadKnowledge, null, Classification.Internal);
            grant.Approve(seed.Owner.Id);
            db.Add(grant);
            await db.SaveChangesAsync();
            readerId = reader.Id;
        }

        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var readerClient = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, readerId.Value);
        var url = McpUrl(seed);

        using var schemas = await CallToolAsync(planner, url, 1, new { name = "list_schemas", arguments = new { } });
        var functional = McpJson.Payload(schemas.RootElement).GetProperty("schemas").EnumerateArray()
            .Where(schema => schema.GetProperty("typeId").GetString() == "requirements.functional")
            .ToArray();
        Assert.Equal(["1.0", "1.1"], functional.Select(schema => schema.GetProperty("schemaVersion").GetString()));
        Assert.All(functional, schema => Assert.True(schema.GetProperty("isCanonical").GetBoolean()));
        Assert.Equal("1.1", Assert.Single(functional, schema => schema.GetProperty("isLatest").GetBoolean())
            .GetProperty("schemaVersion").GetString());

        using var relations = await CallToolAsync(planner, url, 2, new { name = "list_relation_types", arguments = new { } });
        var satisfies = Assert.Single(
            McpJson.Payload(relations.RootElement).GetProperty("relationTypes").EnumerateArray(),
            relation => relation.GetProperty("code").GetString() == "satisfies");
        Assert.Equal("is satisfied by", satisfies.GetProperty("inversePhrase").GetString());
        Assert.Contains("meets a requirement", satisfies.GetProperty("meaning").GetString(), StringComparison.Ordinal);
        Assert.Empty(satisfies.GetProperty("details").EnumerateArray());
        var uses = Assert.Single(
            McpJson.Payload(relations.RootElement).GetProperty("relationTypes").EnumerateArray(),
            relation => relation.GetProperty("code").GetString() == "uses");
        var mode = Assert.Single(uses.GetProperty("details").EnumerateArray(), field => field.GetProperty("name").GetString() == "mode");
        Assert.Equal(["sync", "async"], mode.GetProperty("choices").EnumerateArray().Select(choice => choice.GetString()!));

        // Relations kept only for existing designs are not offered to agents.
        var offered = McpJson.Payload(relations.RootElement).GetProperty("relationTypes").EnumerateArray().Select(relation => relation.GetProperty("code").GetString()).ToArray();
        Assert.Contains("verifies", offered);
        Assert.DoesNotContain("approved_by", offered);
        Assert.DoesNotContain("generated_by", offered);
        Assert.Contains(satisfies.GetProperty("allowedSourceTypeIds").EnumerateArray(), type => type.GetString() == "architecture.decision");
        Assert.Contains(satisfies.GetProperty("allowedTargetTypeIds").EnumerateArray(), type => type.GetString() == "requirements.functional");

        using var listed = await readerClient.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 3, McpMethods.ListTools, new { }));
        using var listedDoc = await listed.Content.ReadFromJsonAsync<JsonDocument>();
        var names = listedDoc!.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToHashSet();
        Assert.Contains("list_schemas", names);
        Assert.DoesNotContain("list_relation_types", names);
        await AssertRefusedAsync(readerClient, url, 4, new { }, -32003, "forbidden", "list_relation_types", "list_relation_types");
    }

    [Fact]
    public async Task Plan_expansion_stays_a_proposal_until_a_human_accepts_the_child()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var bundle = Core($"expand-{Guid.NewGuid():N}", new[] { Note("root", content: """{"summary":"Checkout"}""") },
            new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } });
        using var proposed = await CallToolAsync(agent, url, 1, new { name = "propose_initial_plan", arguments = bundle });
        await ApproveImportAsync(seed, McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid());

        Guid rootId;
        using (var before = _factory.Services.CreateScope())
        {
            var db = before.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            rootId = (await db.PlanOutlineNodes.SingleAsync(node => node.ProjectId == seed.Project.Id)).ItemId.Value;
            Assert.Equal(1, await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
        }

        using var expansion = await CallToolAsync(agent, url, 2, new
        {
            name = "propose_plan_expansion",
            arguments = new
            {
                parentItemId = rootId,
                key = "child-module",
                title = "Child module",
                typeId = "doc.note",
                rationale = "Split checkout",
            },
        });
        var expansionResult = McpJson.Payload(expansion.RootElement);
        var expansionId = expansionResult.GetProperty("id").GetGuid();
        Assert.Equal("Proposed", expansionResult.GetProperty("status").GetString());

        // The proposal came with its matching Knowledge item as an unreviewed draft, so there is no item to create by hand.
        var draft = expansionResult.GetProperty("draft");
        Assert.True(draft.GetProperty("created").GetBoolean());
        Assert.True(draft.GetProperty("hasContent").GetBoolean());
        Assert.Equal("child-module", draft.GetProperty("key").GetString());
        Assert.Equal("Proposed", draft.GetProperty("state").GetString());
        var childId = draft.GetProperty("itemId").GetGuid();

        // Nothing is approved and the outline is unchanged: the proposal and its draft wait for a person.
        using (var held = _factory.Services.CreateScope())
        {
            var db = held.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            Assert.Equal(2, await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
            Assert.Equal(1, await db.PlanOutlineNodes.CountAsync(node => node.ProjectId == seed.Project.Id));
        }

        // The reviewer approves the draft's revision and then accepts the proposal against it.
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var tenant = seed.Tenant.Id.Value;
        Guid revisionId;
        using (var lookup = _factory.Services.CreateScope())
        {
            var db = lookup.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            revisionId = (await db.KnowledgeRevisions.SingleAsync(row => row.KnowledgeItemId == new KnowledgeItemId(childId))).Id.Value;
        }

        using var approved = await owner.PostAsJsonAsync(
            $"/tenants/{tenant}/knowledge/{childId}/approve",
            new ReviewRevisionRequest(revisionId, "Reviewed"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        // What Studio sees once the draft is approved: the same item, reviewed, with its key, title and type unchanged,
        // so the Plan outline can offer it for acceptance.
        using var listed = await owner.GetAsync($"/tenants/{tenant}/projects/{seed.Project.Id.Value}/knowledge");
        using var listing = await ReadOkAsync<JsonDocument>(listed, HttpStatusCode.OK);
        var shown = Assert.Single(listing.RootElement.EnumerateArray(), row => row.GetProperty("id").GetGuid() == childId);
        Assert.Equal("Reviewed", shown.GetProperty("reviewState").GetString());
        Assert.Equal("child-module", shown.GetProperty("key").GetString());
        Assert.Equal("Child module", shown.GetProperty("title").GetString());
        Assert.Equal("doc.note", shown.GetProperty("typeId").GetString());
        Assert.Equal(revisionId, shown.GetProperty("currentRevisionId").GetGuid());

        using var decided = await owner.PostAsJsonAsync(
            $"/tenants/{tenant}/projects/{seed.Project.Id.Value}/plan/proposals/{expansionId}/decide",
            new { acceptedItemId = childId },
            JsonOptions);
        using var decision = await ReadOkAsync<JsonDocument>(decided, HttpStatusCode.OK);
        Assert.Equal("Accepted", decision.RootElement.GetProperty("status").GetString());

        using var outline = await CallToolAsync(agent, url, 3, new { name = "read_plan_outline", arguments = new { } });
        var childNode = Assert.Single(
            McpJson.Payload(outline.RootElement).GetProperty("nodes").EnumerateArray(),
            node => node.GetProperty("itemId").GetGuid() == childId);
        Assert.Equal(rootId, childNode.GetProperty("parentItemId").GetGuid());
    }

    [Fact]
    public async Task An_agent_proposes_work_and_nothing_is_claimable_until_a_person_creates_it()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var plan = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(
                suffix,
                new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
                """{"context":"Checkout","decision":"Use the ledger"}""",
                """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}""",
                relation: "depends_on"),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());

        Guid decisionId, w1Id;
        Guid decisionRevision;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var decision = await db.KnowledgeItems.SingleAsync(i => i.ProjectId == seed.Project.Id && i.Key == $"ADR-{suffix}");
            decisionId = decision.Id.Value;
            decisionRevision = decision.CurrentRevisionId!.Value;
            w1Id = (await db.WorkItems.SingleAsync(w => w.ProjectId == seed.Project.Id && w.Key == $"W1-{suffix}")).Id.Value;
        }

        // The decision depends on the requirement, and W1 delivers that requirement, so the proposal waits for W1
        // without the agent having to say so.
        using var proposed = await CallToolAsync(agent, url, 2, new
        {
            name = "propose_work_item",
            arguments = new
            {
                knowledgeItemId = decisionId,
                key = $"W3-{suffix}",
                title = "Wire the ledger",
                description = "Connect checkout to the ledger. Acceptance: a paid order appears in the ledger.",
            },
        });
        var result = McpJson.Payload(proposed.RootElement);
        var proposalId = result.GetProperty("id").GetGuid();
        Assert.Equal("Proposed", result.GetProperty("status").GetString());
        Assert.Equal(w1Id, Assert.Single(result.GetProperty("dependsOn").GetProperty("inferredFromGraph").EnumerateArray()).GetGuid());
        Assert.Empty(result.GetProperty("dependsOn").GetProperty("named").EnumerateArray());

        // Nothing exists as work yet, and the same key cannot be proposed twice.
        using (var held = _factory.Services.CreateScope())
        {
            var db = held.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            Assert.False(await db.WorkItems.AnyAsync(w => w.ProjectId == seed.Project.Id && w.Key == $"W3-{suffix}"));
        }
        await AssertRefusedAsync(agent, url, 3, new
        {
            knowledgeItemId = decisionId, key = $"W3-{suffix}", title = "Again", description = "Again",
        }, -32009, "conflict", "already waiting", "propose_work_item");

        // The proposer cannot decide its own proposal; the owner can, and accepting creates linked, wired work.
        var tenant = seed.Tenant.Id.Value;
        var basePath = $"/tenants/{tenant}/projects/{seed.Project.Id.Value}/plan/work-proposals";
        using (var listed = await owner.GetAsync(basePath))
        {
            using var list = await ReadOkAsync<JsonDocument>(listed, HttpStatusCode.OK);
            Assert.Equal(proposalId, Assert.Single(list.RootElement.EnumerateArray()).GetProperty("id").GetGuid());
        }
        using var accepted = await owner.PostAsJsonAsync($"{basePath}/{proposalId}/decide", new { accept = true, note = "Looks right" }, JsonOptions);
        using var decision2 = await ReadOkAsync<JsonDocument>(accepted, HttpStatusCode.OK);
        Assert.Equal("Accepted", decision2.RootElement.GetProperty("proposal").GetProperty("status").GetString());
        var createdId = decision2.RootElement.GetProperty("workItemId").GetGuid();

        using (var after = _factory.Services.CreateScope())
        {
            var db = after.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var created = await db.WorkItems.SingleAsync(w => w.Id == new WorkItemId(createdId));
            Assert.Equal($"W3-{suffix}", created.Key);
            var edge = Assert.Single(await db.WorkItemDependencies.Where(d => d.WorkItemId == created.Id).ToListAsync());
            Assert.Equal(w1Id, edge.DependsOnId.Value);
            var link = Assert.Single(await db.PlanWorkLinks.Where(l => l.WorkItemId == created.Id).ToListAsync());
            Assert.Equal(decisionId, link.KnowledgeItemId.Value);
            Assert.Equal(decisionRevision, link.RevisionId.Value);
        }

        // It is decided once.
        using var again = await owner.PostAsJsonAsync($"{basePath}/{proposalId}/decide", new { accept = true }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task A_work_proposal_can_be_rejected_and_needs_a_reviewed_item()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        using var plan = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = Core($"work-{Guid.NewGuid():N}", new[] { Note("root", content: """{"summary":"Checkout"}""") },
                new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } }),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());
        Guid rootId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            rootId = (await db.PlanOutlineNodes.SingleAsync(n => n.ProjectId == seed.Project.Id)).ItemId.Value;
        }

        // An unknown dependency is refused before anything is filed.
        await AssertRefusedAsync(agent, url, 2, new
        {
            knowledgeItemId = rootId, key = "W-X", title = "X", description = "X", dependsOn = new[] { Guid.NewGuid() },
        }, -32004, "not-found", "Dependency", "propose_work_item");

        using var proposed = await CallToolAsync(agent, url, 3, new
        {
            name = "propose_work_item",
            arguments = new { knowledgeItemId = rootId, key = "W-OK", title = "Build it", description = "Build the checkout module." },
        });
        var proposalId = McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid();

        var basePath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan/work-proposals";
        using var rejected = await owner.PostAsJsonAsync($"{basePath}/{proposalId}/decide", new { accept = false, note = "Too broad" }, JsonOptions);
        using var body = await ReadOkAsync<JsonDocument>(rejected, HttpStatusCode.OK);
        Assert.Equal("Rejected", body.RootElement.GetProperty("proposal").GetProperty("status").GetString());
        Assert.Equal("Too broad", body.RootElement.GetProperty("proposal").GetProperty("decisionNote").GetString());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("workItemId").ValueKind);

        using var db2 = _factory.Services.CreateScope();
        Assert.False(await db2.ServiceProvider.GetRequiredService<DevWeaveDbContext>().WorkItems.AnyAsync(w => w.Key == "W-OK"));
    }

    [Fact]
    public async Task Work_proposals_are_refused_once_the_requirement_moves_and_nobody_reviews_their_own()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        using var plan = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = Core($"edge-{Guid.NewGuid():N}", new[] { Note("root", content: """{"summary":"Checkout"}""") },
                new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } }),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());
        Guid rootId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            rootId = (await db.PlanOutlineNodes.SingleAsync(n => n.ProjectId == seed.Project.Id)).ItemId.Value;
        }

        var basePath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan/work-proposals";
        using var agentProposal = await CallToolAsync(agent, url, 2, new
        {
            name = "propose_work_item",
            arguments = new { knowledgeItemId = rootId, key = "W-AGENT", title = "Agent work", description = "Build the module." },
        });
        var agentProposalId = McpJson.Payload(agentProposal.RootElement).GetProperty("id").GetGuid();

        // A person can propose too, but cannot be the one to decide it.
        using var ownProposal = await owner.PostAsJsonAsync(basePath,
            new { knowledgeItemId = rootId, key = "W-OWN", title = "Own work", description = "Do it myself." }, JsonOptions);
        using var ownBody = await ReadOkAsync<JsonDocument>(ownProposal, HttpStatusCode.Created);
        var ownId = ownBody.RootElement.GetProperty("id").GetGuid();
        using var selfDecision = await owner.PostAsJsonAsync($"{basePath}/{ownId}/decide", new { accept = true }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, selfDecision.StatusCode);

        // The owner revises the requirement: the work was written against older content.
        using var revised = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/knowledge/{rootId}/revisions",
            new AddRevisionRequest(1, "1.0", """{"summary":"Checkout, revised"}""", seed.Owner.Id.Value, "Tighten", null, null),
            JsonOptions);
        var revision = await ReadOkAsync<KnowledgeRevisionResponse>(revised, HttpStatusCode.Created);

        // Nothing new can be proposed against unreviewed content, and the old proposal can only be rejected.
        await AssertRefusedAsync(agent, url, 3, new
        {
            knowledgeItemId = rootId, key = "W-NEW", title = "New", description = "New work.",
        }, -32009, "conflict", "human-reviewed", "propose_work_item");

        using (var approvedRevision = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/knowledge/{rootId}/approve", new ReviewRevisionRequest(revision.Id, "Reviewed")))
            Assert.Equal(HttpStatusCode.OK, approvedRevision.StatusCode);
        using var stale = await owner.PostAsJsonAsync($"{basePath}/{agentProposalId}/decide", new { accept = true }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var rejected = await owner.PostAsJsonAsync($"{basePath}/{agentProposalId}/decide",
            new { accept = false, note = "Superseded by the revision" }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
    }

    /// <summary>A project whose plan holds a decision and the requirement under it, with one relation from the first to the second.</summary>
    private async Task<(Guid Decision, Guid Requirement)> SeedRelatedItemsAsync(Seed seed, HttpClient agent, string relation)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var plan = await CallToolAsync(agent, McpUrl(seed), 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(
                suffix,
                new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
                """{"context":"Checkout","decision":"Use the ledger"}""",
                """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}""",
                relation),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var byKey = await db.KnowledgeItems.Where(i => i.ProjectId == seed.Project.Id).ToDictionaryAsync(i => i.Key, i => i.Id.Value);
        return (byKey[$"ADR-{suffix}"], byKey[$"FR-{suffix}"]);
    }

    [Fact]
    public async Task An_agent_proposes_relations_and_corrections_and_the_design_changes_when_a_person_accepts()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        var (decision, requirement) = await SeedRelatedItemsAsync(seed, agent, "satisfies");
        var basePath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan/relation-proposals";

        using var before = await CallToolAsync(agent, url, 2, new { name = "list_relations", arguments = new { itemId = requirement } });
        var recorded = Assert.Single(McpJson.Payload(before.RootElement).GetProperty("relations").EnumerateArray());
        Assert.Equal("Checkout decision satisfies Checkout", recorded.GetProperty("reads").GetString());

        using var proposed = await CallToolAsync(agent, url, 3, new
        {
            name = "propose_relations",
            arguments = new
            {
                relations = new object[]
                {
                    new
                    {
                        sourceItemId = requirement, targetItemId = decision, relationTypeCode = "depends_on",
                        rationale = "Checkout cannot take money before the ledger is chosen.", details = new { strength = "blocks" },
                    },
                },
            },
        });
        var filed = Assert.Single(McpJson.Payload(proposed.RootElement).GetProperty("proposals").EnumerateArray());
        Assert.Equal("Checkout depends on Checkout decision", filed.GetProperty("reads").GetString());
        Assert.Equal("Proposed", filed.GetProperty("status").GetString());

        // Nothing is recorded yet, and the same relation is not filed twice.
        using (var held = await CallToolAsync(agent, url, 4, new { name = "list_relations", arguments = new { relationTypeCode = "depends_on" } }))
        {
            Assert.Empty(McpJson.Payload(held.RootElement).GetProperty("relations").EnumerateArray());
            Assert.Single(McpJson.Payload(held.RootElement).GetProperty("yourProposals").EnumerateArray());
        }
        object One(Guid source, Guid target, string code, object? details = null, Guid? replaces = null) => new
        {
            relations = new[] { new { sourceItemId = source, targetItemId = target, relationTypeCode = code, rationale = "Because.", details, replacesRelationshipId = replaces } },
        };
        await AssertRefusedAsync(agent, url, 5, One(requirement, decision, "depends_on"), -32009, "conflict", "already proposed", "propose_relations");

        // The owner reads it with its details, and accepting records it with the agent's reason.
        using (var listed = await owner.GetAsync(basePath))
        {
            using var list = await ReadOkAsync<JsonDocument>(listed, HttpStatusCode.OK);
            var waiting = Assert.Single(list.RootElement.EnumerateArray());
            Assert.Equal("blocks", waiting.GetProperty("details").GetProperty("strength").GetString());
            Assert.Equal(JsonValueKind.Null, waiting.GetProperty("replaces").ValueKind);
        }
        Guid relationshipId;
        using (var accepted = await owner.PostAsJsonAsync($"{basePath}/{filed.GetProperty("id").GetGuid()}/decide", new { accept = true, note = "Agreed" }, JsonOptions))
        {
            using var body = await ReadOkAsync<JsonDocument>(accepted, HttpStatusCode.OK);
            relationshipId = body.RootElement.GetProperty("relationshipId").GetGuid();
        }
        using (var again = await owner.PostAsJsonAsync($"{basePath}/{filed.GetProperty("id").GetGuid()}/decide", new { accept = true }, JsonOptions))
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // The agent reads the outcome, and can only propose the same two items again as a correction.
        using (var after = await CallToolAsync(agent, url, 6, new { name = "list_relations", arguments = new { relationTypeCode = "depends_on" } }))
        {
            var relation = Assert.Single(McpJson.Payload(after.RootElement).GetProperty("relations").EnumerateArray());
            Assert.Equal(relationshipId, relation.GetProperty("id").GetGuid());
            Assert.Equal("blocks", relation.GetProperty("details").GetProperty("strength").GetString());
            Assert.Equal("Checkout cannot take money before the ledger is chosen.", relation.GetProperty("rationale").GetString());
            var own = Assert.Single(McpJson.Payload(after.RootElement).GetProperty("yourProposals").EnumerateArray());
            Assert.Equal("Accepted", own.GetProperty("status").GetString());
            Assert.Equal("Agreed", own.GetProperty("decisionNote").GetString());
        }
        await AssertRefusedAsync(agent, url, 7, One(requirement, decision, "depends_on"), -32009, "conflict", relationshipId.ToString(), "propose_relations");

        using var correction = await CallToolAsync(agent, url, 8, new
        {
            name = "propose_relations",
            arguments = One(requirement, decision, "depends_on", new { strength = "needs" }, relationshipId),
        });
        var change = Assert.Single(McpJson.Payload(correction.RootElement).GetProperty("proposals").EnumerateArray());
        Assert.Equal("blocks", change.GetProperty("replaces").GetProperty("details").GetProperty("strength").GetString());
        using (var accepted = await owner.PostAsJsonAsync($"{basePath}/{change.GetProperty("id").GetGuid()}/decide", new { accept = true }, JsonOptions))
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var edges = await scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>().Relationships
            .Where(r => r.ProjectId == seed.Project.Id && r.RelationTypeCode == "depends_on").ToListAsync();
        Assert.Equal(2, edges.Count);
        Assert.Equal(relationshipId, Assert.Single(edges, r => r.Status == RelationshipStatus.Revoked).Id.Value);
        Assert.Contains("needs", Assert.Single(edges, r => r.Status == RelationshipStatus.Active).Details);
    }

    [Fact]
    public async Task Proposed_relations_are_filed_together_or_not_at_all_and_a_rejection_reaches_the_agent()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        var (decision, requirement) = await SeedRelatedItemsAsync(seed, agent, "satisfies");
        var basePath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan/relation-proposals";
        object Relation(Guid source, Guid target, string code, object? details = null, string rationale = "Because.") =>
            new { sourceItemId = source, targetItemId = target, relationTypeCode = code, rationale, details };
        var good = Relation(requirement, decision, "depends_on");

        Task RefusedAsync(int id, int code, string kind, string message, params object[] relations) =>
            AssertRefusedAsync(agent, url, id, new { relations }, code, kind, message, "propose_relations");

        await RefusedAsync(2, -32602, "invalid", "between 1 and 50");
        await RefusedAsync(3, -32602, "invalid", "relations[1]: Relation type 'implements' does not allow", good, Relation(decision, requirement, "implements"));
        await RefusedAsync(4, -32602, "invalid", "satisfies", good, Relation(decision, requirement, "implements"));
        await RefusedAsync(5, -32602, "invalid", "relations[1].details.strength: Must be one of: blocks, needs, prefers.", Relation(decision, requirement, "references"),
            Relation(requirement, decision, "depends_on", new { strength = "very" }));
        await RefusedAsync(6, -32602, "invalid", "rationale", Relation(requirement, decision, "depends_on", rationale: " "));
        await RefusedAsync(7, -32004, "not-found", "Target item", Relation(requirement, Guid.NewGuid(), "depends_on"));
        await RefusedAsync(8, -32602, "invalid", "to itself", Relation(requirement, requirement, "depends_on"));
        await RefusedAsync(9, -32009, "conflict", "relations[1]", good, good);
        await RefusedAsync(10, -32009, "conflict", "already recorded", Relation(decision, requirement, "satisfies"));

        // An item above the agent's ceiling cannot be found, and neither can its relations.
        using var created = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/knowledge",
            new CreateKnowledgeItemRequest($"SEC-{Guid.NewGuid():N}"[..12], "Salary rules", Classification.Restricted, RepresentationKind.StructuredData,
                "architecture.decision", "1.0", seed.Owner.Id.Value), JsonOptions);
        var secret = (await ReadOkAsync<KnowledgeItemResponse>(created, HttpStatusCode.Created)).Id;
        using (var connected = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/relationships",
                   new { sourceItemId = requirement, targetItemId = secret, relationTypeCode = "references", createdBy = seed.Owner.Id.Value }, JsonOptions))
            Assert.Equal(HttpStatusCode.Created, connected.StatusCode);
        await RefusedAsync(11, -32004, "not-found", "Target item", Relation(requirement, secret, "depends_on"));
        using (var visible = await CallToolAsync(agent, url, 12, new { name = "list_relations", arguments = new { } }))
        {
            Assert.Equal("satisfies", Assert.Single(McpJson.Payload(visible.RootElement).GetProperty("relations").EnumerateArray())
                .GetProperty("relationTypeCode").GetString());
            Assert.Empty(McpJson.Payload(visible.RootElement).GetProperty("yourProposals").EnumerateArray());
        }

        using var proposed = await CallToolAsync(agent, url, 13, new { name = "propose_relations", arguments = new { relations = new[] { good } } });
        var proposalId = Assert.Single(McpJson.Payload(proposed.RootElement).GetProperty("proposals").EnumerateArray()).GetProperty("id").GetGuid();
        using (var rejected = await owner.PostAsJsonAsync($"{basePath}/{proposalId}/decide", new { accept = false, note = "The ledger is optional" }, JsonOptions))
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        using (var outcome = await CallToolAsync(agent, url, 14, new { name = "list_relations" }))
        {
            var own = Assert.Single(McpJson.Payload(outcome.RootElement).GetProperty("yourProposals").EnumerateArray());
            Assert.Equal("Rejected", own.GetProperty("status").GetString());
            Assert.Equal("The ledger is optional", own.GetProperty("decisionNote").GetString());
        }

        // A person can propose as well, but somebody else decides.
        using var ownProposal = await owner.PostAsJsonAsync(basePath, new { relations = new[] { good } }, JsonOptions);
        using var ownBody = await ReadOkAsync<JsonDocument>(ownProposal, HttpStatusCode.Created);
        var ownId = Assert.Single(ownBody.RootElement.GetProperty("proposals").EnumerateArray()).GetProperty("id").GetGuid();
        using var selfDecision = await owner.PostAsJsonAsync($"{basePath}/{ownId}/decide", new { accept = true }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, selfDecision.StatusCode);
    }

    [Fact]
    public async Task The_first_plan_can_give_relations_a_reason_and_details_and_lists_a_relation_twice_without_harm()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var outline = new object[] { new { itemRef = "a", parentRef = (string?)null, position = 0 }, new { itemRef = "b", parentRef = "a", position = 0 } };
        object Bundle(params object[] relations) => Core($"rel-{Guid.NewGuid():N}", [Note("a"), Note("b")], outline, relations);

        await AssertRefusedAsync(agent, url, 1, Bundle(new { sourceRef = "a", targetRef = "b", relationTypeCode = "depends_on", details = new { reason = "x" } }),
            -32602, "invalid", "relation 'a depends_on b' details.reason");

        using var plan = await CallToolAsync(agent, url, 2, new
        {
            name = "propose_initial_plan",
            arguments = Bundle(
                new { sourceRef = "a", targetRef = "b", relationTypeCode = "depends_on", rationale = "b defines the terms", details = new { strength = "needs" } },
                new { sourceRef = "a", targetRef = "b", relationTypeCode = "depends_on" },
                new { sourceRef = "a", targetRef = "b", relationTypeCode = "conflicts_with" },
                new { sourceRef = "b", targetRef = "a", relationTypeCode = "conflicts_with" }),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var edges = await scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>().Relationships.Where(r => r.ProjectId == seed.Project.Id).ToListAsync();
        Assert.Equal(2, edges.Count);
        var dependsOn = Assert.Single(edges, r => r.RelationTypeCode == "depends_on");
        Assert.Equal("b defines the terms", dependsOn.Rationale);
        Assert.Equal("""{"strength": "needs"}""", dependsOn.Details);
    }

    /// <summary>An item as its template's worked example shows it, so the content is valid for its type.</summary>
    private static object Example(string @ref, string title, string typeId, Func<string, string>? change = null)
    {
        var template = KnowledgeTemplates.Find(typeId)!;
        return new
        {
            @ref,
            key = $"{@ref.ToUpperInvariant()}-{Guid.NewGuid():N}"[..14],
            title,
            typeId,
            schemaVersion = template.Version,
            classification = "Internal",
            representationKind = "StructuredData",
            content = change is null ? template.Example : change(template.Example),
            reason = "Design",
        };
    }

    /// <summary>
    /// Publishes a flat plan under a vision, whose one work item is linked to the first item given, and returns the ids of its
    /// items by title. Nothing is said by where an item sits, so the relations have to say it.
    /// </summary>
    private async Task<(string WorkKey, Dictionary<string, Guid> Items)> SeedBuildableAsync(Seed seed, object[] knowledge, object[] relations)
    {
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var refs = knowledge.Select(item => (string)item.GetType().GetProperty("ref")!.GetValue(item)!).ToArray();
        var workKey = $"W-{Guid.NewGuid():N}"[..12];
        using var plan = await CallToolAsync(planner, McpUrl(seed), 1, new
        {
            name = "propose_initial_plan",
            arguments = new
            {
                idempotencyKey = $"bundle-{Guid.NewGuid():N}",
                requireEmptyProject = true,
                knowledge = knowledge.Prepend(Example("root", "Cakes for everyone", "strategy.vision")).ToArray(),
                outline = refs.Prepend("root").Select((name, index) => new { itemRef = name, parentRef = index == 0 ? null : "root", position = Math.Max(0, index - 1) }).ToArray(),
                relations,
                milestones = Array.Empty<object>(),
                workItems = new[] { new { @ref = "w", key = workKey, title = "Deliver it", description = "Build it.", milestoneRef = (string?)null, priority = "Normal", dependsOnRefs = Array.Empty<string>() } },
                workLinks = new[] { new { workItemRef = "w", knowledgeRef = refs[0] } },
            },
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());
        using var scope = _factory.Services.CreateScope();
        return (workKey, await scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>().KnowledgeItems
            .Where(i => i.ProjectId == seed.Project.Id).ToDictionaryAsync(i => i.Title, i => i.Id.Value));
    }

    private static JsonElement[] Section(JsonElement bundle, string name) =>
        bundle.GetProperty("sections").EnumerateArray().Where(section => section.GetProperty("section").GetString() == name)
            .SelectMany(section => section.GetProperty("items").EnumerateArray()).ToArray();

    private static string[] Titles(JsonElement bundle, string section) =>
        Section(bundle, section).Select(item => item.GetProperty("title").GetString()!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Claimed_work_comes_with_everything_the_design_says_about_building_it()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        var (workKey, items) = await SeedBuildableAsync(seed,
            [
                Example("req", "Order a custom cake", "requirements.functional"),
                Example("cmp", "Order service", "architecture.component", example => example.Replace("\"responsibility\":\"", "\"responsibility\":\"Books a Slot for every cake. ", StringComparison.Ordinal)),
                Example("ent", "Cake order", "domain.entity"),
                Example("tc", "Ordering for a free date", "verification.test-case"),
                Example("term", "Slot", "domain.term"),
                Example("unused", "Voucher wallet", "domain.term", example => example.Replace("Slot", "Voucher wallet", StringComparison.Ordinal).Replace("Baking place", "Gift purse", StringComparison.Ordinal)),
                Example("goal", "Fewer phone orders", "strategy.goal"),
            ],
            [
                new { sourceRef = "cmp", targetRef = "req", relationTypeCode = "satisfies" },
                new { sourceRef = "cmp", targetRef = "ent", relationTypeCode = "writes", rationale = "It creates the order.", details = new { operations = new[] { "create" } } },
                new { sourceRef = "tc", targetRef = "req", relationTypeCode = "verifies" },
                new { sourceRef = "req", targetRef = "goal", relationTypeCode = "contributes_to" },
            ]);

        using var claimed = await CallToolAsync(executor, url, 2, new { name = "claim_next_ready_work_item", arguments = new { estimateMinMinutes = 5, estimateMaxMinutes = 30 } });
        var bundle = McpJson.Payload(claimed.RootElement).GetProperty("bundle");

        Assert.Equal(workKey, bundle.GetProperty("workItem").GetProperty("key").GetString());
        Assert.Empty(bundle.GetProperty("warnings").EnumerateArray());
        var build = Assert.Single(Section(bundle, "build"));
        Assert.Equal("Functional requirement", build.GetProperty("type").GetString());
        Assert.True(build.GetProperty("approved").GetBoolean());
        Assert.NotEmpty(build.GetProperty("content").GetProperty("acceptanceCriteria").EnumerateArray());
        // Its fields come in the template's order, not in the order the database happens to keep them.
        var written = build.GetProperty("content").EnumerateObject().Select(property => property.Name).ToArray();
        Assert.Equal(KnowledgeTemplates.Find("requirements.functional")!.Fields.Select(field => field.Name).Append("facets").Where(written.Contains), written);
        Assert.Equal(["Ordering for a free date"], Titles(bundle, "checks"));
        Assert.Equal(["Order service"], Titles(bundle, "parts"));
        Assert.Equal(["Slot"], Titles(bundle, "terms"));
        Assert.Equal(["Cakes for everyone", "Fewer phone orders"], Titles(bundle, "purpose"));
        Assert.All(Section(bundle, "purpose"), item => Assert.False(item.TryGetProperty("content", out _)));
        Assert.Equal("Order service writes Cake order. What it does to the data: create. Because: It creates the order.",
            Assert.Single(Assert.Single(Section(bundle, "data")).GetProperty("connections").EnumerateArray()).GetString());
        Assert.Equal(JsonValueKind.Array, bundle.GetProperty("technology").ValueKind);
        Assert.False(bundle.TryGetProperty("withheld", out _));

        // The owner changes the requirement and the service. The work keeps the requirement it was approved for, and the agent is told.
        async Task ReviseAsync(string title, string typeId)
        {
            var template = KnowledgeTemplates.Find(typeId)!;
            using var revised = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/knowledge/{items[title]}/revisions",
                new AddRevisionRequest(1, template.Version, template.Example, seed.Owner.Id.Value, "Rework", null, null), JsonOptions);
            Assert.Equal(HttpStatusCode.Created, revised.StatusCode);
        }
        await ReviseAsync("Order a custom cake", "requirements.functional");
        await ReviseAsync("Order service", "architecture.component");
        using var reread = await CallToolAsync(executor, url, 3, new { name = "get_implementation_bundle", arguments = new { key = workKey } });
        var later = McpJson.Payload(reread.RootElement);
        Assert.Equal(1, Assert.Single(Section(later, "build")).GetProperty("revisionNumber").GetInt32());
        Assert.True(Assert.Single(Section(later, "build")).GetProperty("approved").GetBoolean());
        Assert.False(Assert.Single(Section(later, "parts")).GetProperty("approved").GetBoolean());
        var warnings = later.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()!).ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.Contains(warnings, warning => warning.Contains("This is revision 1", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.StartsWith("Not approved yet", StringComparison.Ordinal));

        // Any item can be read the same way.
        using var part = await CallToolAsync(executor, url, 4, new { name = "get_implementation_bundle", arguments = new { knowledgeItemId = items["Order service"] } });
        Assert.Equal(["Order service"], Titles(McpJson.Payload(part.RootElement), "build"));
        Assert.Equal(["Order a custom cake"], Titles(McpJson.Payload(part.RootElement), "requirements"));
        Assert.Equal(["Ordering for a free date"], Titles(McpJson.Payload(part.RootElement), "checks"));
        await AssertRefusedAsync(executor, url, 5, new { }, -32602, "invalid", "Provide workItemId", "get_implementation_bundle");
        await AssertRefusedAsync(executor, url, 6, new { knowledgeItemId = Guid.NewGuid() }, -32004, "not-found", "not found", "get_implementation_bundle");
    }

    [Fact]
    public async Task An_agent_that_takes_work_a_person_sent_back_reads_why()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        await SeedBuildableAsync(seed, [Example("req", "Order a custom cake", "requirements.functional")], []);
        async Task<JsonElement> ClaimAsync(HttpClient who, int id)
        {
            using var claimed = await CallToolAsync(who, url, id, new { name = "claim_next_ready_work_item", arguments = new { estimateMinMinutes = 5, estimateMaxMinutes = 30 } });
            return McpJson.Payload(claimed.RootElement).Clone();
        }

        // The first time there is nothing to tell but the claim itself, and the types are explained once each.
        var first = await ClaimAsync(executor, 2);
        Assert.Empty(first.GetProperty("bundle").GetProperty("warnings").EnumerateArray());
        Assert.Equal("You", Assert.Single(first.GetProperty("bundle").GetProperty("history").EnumerateArray()).GetProperty("who").GetString());
        Assert.Equal(KnowledgeTemplates.Find("requirements.functional")!.UseFor,
            first.GetProperty("bundle").GetProperty("types").GetProperty("Functional requirement").GetString());

        var workId = first.GetProperty("workItem").GetProperty("id").GetGuid();
        using (await CallToolAsync(executor, url, 3, new { name = "report_work_item", arguments = new { workItemId = workId, state = "Completed", reason = "Ordering works; 12 tests pass." } })) { }
        var route = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/work-items";
        async Task<int> VersionAsync()
        {
            using var listed = await owner.GetAsync(route);
            using var items = await ReadOkAsync<JsonDocument>(listed, HttpStatusCode.OK);
            return Assert.Single(items.RootElement.EnumerateArray()).GetProperty("version").GetInt32();
        }
        using (var sentBack = await owner.PostAsJsonAsync($"{route}/{workId}/send-back", new { reason = "Sundays can be chosen.", expectedVersion = await VersionAsync() }, JsonOptions))
            Assert.Equal(HttpStatusCode.OK, sentBack.StatusCode);

        // Another agent takes it. The reason is the first thing it reads, and it learns that something exists already.
        var second = (await ClaimAsync(planner, 4)).GetProperty("bundle");
        var warning = Assert.Single(second.GetProperty("warnings").EnumerateArray()).GetString()!;
        Assert.Contains("a person sent it back: \"Sundays can be chosen.\"", warning, StringComparison.Ordinal);
        Assert.Equal(["Another agent started on it", "Another agent reported it finished", "A person sent it back", "You started on it"],
            second.GetProperty("history").EnumerateArray().Select(entry => $"{entry.GetProperty("who").GetString()} {entry.GetProperty("what").GetString()}"));

        // Left unfinished is not the same as sent back, but the next one should know about it too.
        using (await CallToolAsync(planner, url, 5, new { name = "report_work_item", arguments = new { workItemId = workId, state = "Completed", reason = "Sundays are closed now." } })) { }
        using (var again = await owner.PostAsJsonAsync($"{route}/{workId}/verify", new { reason = "Tried a Sunday.", expectedVersion = await VersionAsync() }, JsonOptions))
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        using var read = await CallToolAsync(executor, url, 6, new { name = "get_implementation_bundle", arguments = new { workItemId = workId } });
        Assert.Empty(McpJson.Payload(read.RootElement).GetProperty("warnings").EnumerateArray());
    }

    [Fact]
    public async Task A_bundle_leaves_out_what_the_agent_may_not_read_and_a_person_sees_that_it_does()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var (workKey, items) = await SeedBuildableAsync(seed, [Example("req", "Order a custom cake", "requirements.functional")], []);
        var root = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}";
        using var created = await owner.PostAsJsonAsync($"{root}/knowledge",
            new CreateKnowledgeItemRequest($"TC-{Guid.NewGuid():N}"[..12], "Secret shopper script", Classification.Restricted, RepresentationKind.StructuredData,
                "verification.test-case", "1.0", seed.Owner.Id.Value), JsonOptions);
        var secret = (await ReadOkAsync<KnowledgeItemResponse>(created, HttpStatusCode.Created)).Id;
        using (var connected = await owner.PostAsJsonAsync($"{root}/relationships",
                   new { sourceItemId = secret, targetItemId = items["Order a custom cake"], relationTypeCode = "verifies" }, JsonOptions))
            Assert.Equal(HttpStatusCode.Created, connected.StatusCode);

        using var read = await CallToolAsync(executor, McpUrl(seed), 2, new { name = "get_implementation_bundle", arguments = new { key = workKey } });
        Assert.DoesNotContain("Secret shopper", read.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.False(McpJson.Payload(read.RootElement).TryGetProperty("withheld", out _));

        Guid workId;
        using (var scope = _factory.Services.CreateScope())
            workId = (await scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>().WorkItems.SingleAsync(w => w.ProjectId == seed.Project.Id)).Id.Value;
        async Task<JsonElement> AsOwnerAsync(string query)
        {
            using var response = await owner.GetAsync($"{root}/plan/bundle?{query}");
            using var body = await ReadOkAsync<JsonDocument>(response, HttpStatusCode.OK);
            return body.RootElement.Clone();
        }
        var asAgent = await AsOwnerAsync($"workItemId={workId}");
        Assert.Equal(1, asAgent.GetProperty("withheld").GetInt32());
        Assert.Empty(Section(asAgent, "checks"));
        var inFull = await AsOwnerAsync($"workItemId={workId}&classification=Restricted");
        Assert.Equal(["Secret shopper script"], Titles(inFull, "checks"));
        // Nobody has written the script yet, and the bundle says so instead of looking complete.
        Assert.True(Assert.Single(Section(inFull, "checks")).GetProperty("noContentYet").GetBoolean());
        using var nothing = await owner.GetAsync($"{root}/plan/bundle");
        Assert.Equal(HttpStatusCode.BadRequest, nothing.StatusCode);

        // An agent that may only do work still gets it, and is told why the design is missing.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            db.RemoveRange(await db.AgentGrants.Where(g => g.AgentId == seed.Executor.Id && g.Capability == AgentCapability.ReadKnowledge).ToListAsync());
            await db.SaveChangesAsync();
        }
        using var claimed = await CallToolAsync(executor, McpUrl(seed), 3, new { name = "claim_next_ready_work_item", arguments = new { estimateMinMinutes = 5, estimateMaxMinutes = 30 } });
        Assert.True(McpJson.Payload(claimed.RootElement).GetProperty("claimed").GetBoolean());
        Assert.Contains("ReadKnowledge", McpJson.Payload(claimed.RootElement).GetProperty("bundle").GetProperty("unavailable").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Work_nobody_linked_brings_the_items_it_names_with_what_reviewers_were_told_in_readable_text()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var planner = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        const string title = "কেক অর্ডার: a baker's view";
        var (_, items) = await SeedBuildableAsync(seed, [Example("vis", "Cakes online", "strategy.vision"), Example("req", title, "requirements.functional")], []);
        var root = $"/tenants/{seed.Tenant.Id.Value}";

        async Task<Guid> AskAsync(string text)
        {
            using var asked = await owner.PostAsJsonAsync($"{root}/knowledge/{items[title]}/questions", new { text }, JsonOptions);
            using var body = await ReadOkAsync<JsonDocument>(asked, HttpStatusCode.Created);
            return body.RootElement.GetProperty("id").GetGuid();
        }
        var answered = await AskAsync("Also on Sundays?");
        await AskAsync("Who bakes it?");
        using (await CallToolAsync(planner, McpUrl(seed), 2, new { name = "answer_knowledge_question", arguments = new { questionId = answered, answer = "No, the bakery is closed." } })) { }

        string key;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            key = (await db.KnowledgeItems.SingleAsync(i => i.Id == new KnowledgeItemId(items[title]))).Key;
            // REQ-1 is not named by REQ-12, and the second work item names nothing.
            db.Add(WorkItem.Create(seed.Tenant.Id, seed.Project.Id, "W-NAMES", "Place an order", $"Governed basis: {key}.", null, null, null, WorkPriority.Normal, seed.Owner.Id));
            db.Add(WorkItem.Create(seed.Tenant.Id, seed.Project.Id, "W-NOTHING", "Tidy up", $"Not about {key}2, nor about a cake.", null, null, null, WorkPriority.Normal, seed.Owner.Id));
            await db.SaveChangesAsync();
        }

        using var read = await CallToolAsync(executor, McpUrl(seed), 3, new { name = "get_implementation_bundle", arguments = new { key = "W-NAMES" } });
        var bundle = McpJson.Payload(read.RootElement);
        Assert.Equal([title], Titles(bundle, "build"));
        var answer = Assert.Single(Assert.Single(Section(bundle, "build")).GetProperty("answers").EnumerateArray());
        Assert.Equal("Also on Sundays?", answer.GetProperty("question").GetString());
        Assert.Equal("No, the bakery is closed.", answer.GetProperty("answer").GetString());
        var warnings = bundle.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()!).ToArray();
        Assert.Contains(warnings, warning => warning.Contains("not linked to a design item", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.Contains("Who bakes it?", StringComparison.Ordinal));

        // The agent reads the text as it was written, and the long part once, not again beside the result.
        var result = read.RootElement.GetProperty("result");
        Assert.Contains(title, result.GetProperty("content")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.False(result.TryGetProperty("sections", out _));

        using var nothing = await CallToolAsync(executor, McpUrl(seed), 4, new { name = "get_implementation_bundle", arguments = new { key = "W-NOTHING" } });
        Assert.Empty(McpJson.Payload(nothing.RootElement).GetProperty("sections").EnumerateArray());
        Assert.Contains("No design item", Assert.Single(McpJson.Payload(nothing.RootElement).GetProperty("warnings").EnumerateArray()).GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bundle_says_what_is_not_settled_and_names_what_did_not_fit()
    {
        var seed = await SeedAsync(planning: true, execution: true);
        using var executor = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Executor.Id.Value);
        var tests = Enumerable.Range(1, 12).Select(n => Example($"tc{n}", $"Test {n:00}", "verification.test-case",
            example => example.Replace("\"objective\":\"", $"\"objective\":\"{new string('x', 4000)} ", StringComparison.Ordinal))).ToArray();
        var (workKey, _) = await SeedBuildableAsync(seed,
            [
                Example("req", "Order a custom cake", "requirements.functional"),
                Example("rule", "Pay before baking", "domain.business-rule"),
                Example("oq", "Full payment or a deposit?", "governance.open-question", _ =>
                    """{"question":"Full payment or a deposit?","whyItMatters":"Checkout depends on it.","blocking":true,"status":"open"}"""),
                .. tests,
            ],
            [
                new { sourceRef = "req", targetRef = "oq", relationTypeCode = "depends_on" },
                new { sourceRef = "req", targetRef = "rule", relationTypeCode = "conflicts_with" },
                .. Enumerable.Range(1, 12).Select(n => new { sourceRef = $"tc{n}", targetRef = "req", relationTypeCode = "verifies" }),
            ]);

        using var read = await CallToolAsync(executor, McpUrl(seed), 2, new { name = "get_implementation_bundle", arguments = new { key = workKey } });
        var bundle = McpJson.Payload(read.RootElement);

        Assert.Equal(["Full payment or a deposit?", "Pay before baking"], Titles(bundle, "openPoints"));
        var warnings = bundle.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()!).ToArray();
        Assert.Contains(warnings, warning => warning.Contains("work has to wait for it", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.Contains("cannot both hold", StringComparison.Ordinal));
        var given = Section(bundle, "checks");
        var leftOut = bundle.GetProperty("leftOut").EnumerateArray().ToArray();
        Assert.Equal(12, given.Length + leftOut.Length);
        Assert.NotEmpty(leftOut);
        Assert.InRange(bundle.GetRawText().Length, 20_000, 60_000);
    }

    [Fact]
    public async Task A_reviewer_asks_the_designing_agent_a_question_and_reads_its_answer_before_deciding()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        using var plan = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = Core($"design-review-{Guid.NewGuid():N}", new[] { Note("root", content: """{"summary":"Checkout"}""") },
                new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } }),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());
        Guid rootId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            rootId = (await db.PlanOutlineNodes.SingleAsync(n => n.ProjectId == seed.Project.Id)).ItemId.Value;
        }

        var tenant = seed.Tenant.Id.Value;
        var itemPath = $"/tenants/{tenant}/knowledge/{rootId}/questions";

        // A person asks about one field of the revision they are reading.
        using var asked = await owner.PostAsJsonAsync(itemPath, new { field = "summary", text = "Why is checkout the first slice?" }, JsonOptions);
        using var askedBody = await ReadOkAsync<JsonDocument>(asked, HttpStatusCode.Created);
        var questionId = askedBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("Open", askedBody.RootElement.GetProperty("status").GetString());
        Assert.Equal("summary", askedBody.RootElement.GetProperty("field").GetString());

        // The agent finds it with the content the reviewer read, and that the item has not moved on.
        using var listed = await CallToolAsync(agent, url, 2, new { name = "list_knowledge_questions", arguments = new { } });
        var open = Assert.Single(McpJson.Payload(listed.RootElement).GetProperty("questions").EnumerateArray());
        Assert.Equal(questionId, open.GetProperty("id").GetGuid());
        Assert.Equal("Why is checkout the first slice?", open.GetProperty("question").GetString());
        Assert.Contains("Checkout", open.GetProperty("content").GetString(), StringComparison.Ordinal);
        Assert.False(open.GetProperty("itemMovedOn").GetBoolean());

        // Agents do not use the people's REST surface, and an empty question is refused.
        using var agentAsk = await agent.PostAsJsonAsync(itemPath, new { text = "I am an agent" }, JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, agentAsk.StatusCode);
        using var empty = await owner.PostAsJsonAsync(itemPath, new { text = "   " }, JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        // The agent answers once; the answer shows up for the person and the question closes.
        using var answered = await CallToolAsync(agent, url, 3, new
        {
            name = "answer_knowledge_question",
            arguments = new { questionId, answer = "It is the smallest slice that proves the whole path end to end." },
        });
        Assert.Equal("Answered", McpJson.Payload(answered.RootElement).GetProperty("status").GetString());
        await AssertRefusedAsync(agent, url, 4, new { questionId, answer = "Again" }, -32009, "conflict", "no longer open", "answer_knowledge_question");

        using var forItem = await owner.GetAsync(itemPath);
        using var itemBody = await ReadOkAsync<JsonDocument>(forItem, HttpStatusCode.OK);
        var shown = Assert.Single(itemBody.RootElement.EnumerateArray());
        Assert.Equal("Answered", shown.GetProperty("status").GetString());
        Assert.Contains("smallest slice", shown.GetProperty("answer").GetString(), StringComparison.Ordinal);

        using var openNow = await CallToolAsync(agent, url, 5, new { name = "list_knowledge_questions" });
        Assert.Empty(McpJson.Payload(openNow.RootElement).GetProperty("questions").EnumerateArray());
        using (var answeredList = await CallToolAsync(agent, url, 51, new { name = "list_knowledge_questions", arguments = new { status = "Answered" } }))
            Assert.False(Assert.Single(McpJson.Payload(answeredList.RootElement).GetProperty("questions").EnumerateArray())
                .GetProperty("answeredByAssistant").GetBoolean());

        // A withdrawn question can no longer be answered.
        using var second = await owner.PostAsJsonAsync(itemPath, new { text = "Never mind this one" }, JsonOptions);
        var secondId = (await ReadOkAsync<JsonDocument>(second, HttpStatusCode.Created)).RootElement.GetProperty("id").GetGuid();
        using var withdrawn = await owner.PostAsync($"{itemPath}/{secondId}/withdraw", null);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        await AssertRefusedAsync(agent, url, 6, new { questionId = secondId, answer = "Too late" }, -32009, "conflict", "no longer open", "answer_knowledge_question");

        // A revision after the question makes it visibly about older content.
        using var third = await owner.PostAsJsonAsync(itemPath, new { field = "summary", text = "Does this cover refunds?" }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, third.StatusCode);
        using var revised = await owner.PostAsJsonAsync($"/tenants/{tenant}/knowledge/{rootId}/revisions",
            new AddRevisionRequest(1, "1.0", """{"summary":"Checkout and refunds"}""", seed.Owner.Id.Value, "Add refunds", null, null), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, revised.StatusCode);
        using var moved = await CallToolAsync(agent, url, 7, new { name = "list_knowledge_questions", arguments = new { } });
        var stale = Assert.Single(McpJson.Payload(moved.RootElement).GetProperty("questions").EnumerateArray());
        Assert.True(stale.GetProperty("itemMovedOn").GetBoolean());
        Assert.Equal(1, stale.GetProperty("askedRevisionNumber").GetInt32());
        Assert.Equal(2, stale.GetProperty("currentRevisionNumber").GetInt32());

        // The project-wide list backs the review queue.
        using var all = await owner.GetAsync($"/tenants/{tenant}/projects/{seed.Project.Id.Value}/knowledge-questions?status=Open");
        using var allBody = await ReadOkAsync<JsonDocument>(all, HttpStatusCode.OK);
        Assert.Single(allBody.RootElement.EnumerateArray());
        using var badStatus = await owner.GetAsync($"/tenants/{tenant}/projects/{seed.Project.Id.Value}/knowledge-questions?status=Nope");
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
    }

    [Fact]
    public async Task A_reviewer_has_the_DevWeave_assistant_answer_a_waiting_question_instead_of_the_designing_agent()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        using var plan = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = Core($"assistant-answer-{Guid.NewGuid():N}", new[] { Note("root", content: """{"summary":"Checkout first, refunds later"}""") },
                new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } }),
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());
        Guid rootId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            rootId = (await db.PlanOutlineNodes.SingleAsync(n => n.ProjectId == seed.Project.Id)).ItemId.Value;
        }

        var tenant = seed.Tenant.Id.Value;
        var itemPath = $"/tenants/{tenant}/knowledge/{rootId}/questions";
        using var asked = await owner.PostAsJsonAsync(itemPath, new { field = "summary", text = "Why do refunds wait?" }, JsonOptions);
        var questionId = (await ReadOkAsync<JsonDocument>(asked, HttpStatusCode.Created)).RootElement.GetProperty("id").GetGuid();
        var answerPath = $"{itemPath}/{questionId}/assistant-answer";

        var model = _factory.Services.GetRequiredService<FakeAssistantModel>();
        model.Reset();

        // While the assistant is off the question keeps waiting for the designing agent, and nothing is sent.
        using (var off = await owner.PostAsync(answerPath, null))
        {
            Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
            Assert.Contains("turned off", await off.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        Assert.Equal(0, model.Calls);

        // Only a workspace Owner or Admin turns the assistant on.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var workspaceOwner = Membership.Invite(seed.Tenant.Id, seed.Owner.Id, MembershipRole.Owner);
            workspaceOwner.Activate();
            db.Add(workspaceOwner);
            await db.SaveChangesAsync();
        }
        using (var on = await owner.PutAsJsonAsync($"/tenants/{tenant}/assistant/settings", new
               {
                   enabled = true, maxClassification = "Confidential", monthlyBudgetUsd = 5m, dailyLimitPerPersonUsd = (decimal?)null,
                   atLimit = "Stop", requireSecondApprover = false,
               }, JsonOptions))
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        using var settings = await ReadOkAsync<JsonDocument>(await owner.GetAsync($"/tenants/{tenant}/assistant/settings"), HttpStatusCode.OK);
        var assistantId = settings.RootElement.GetProperty("assistantPrincipalId").GetGuid();

        // Agents cannot ask the assistant on a person's behalf through the REST surface.
        using (var byAgent = await agent.PostAsync(answerPath, null))
            Assert.Equal(HttpStatusCode.Forbidden, byAgent.StatusCode);

        model.NextText = "Refunds depend on a settled payment, which checkout has to deliver first.";
        using var answered = await owner.PostAsync(answerPath, null);
        using var answeredBody = await ReadOkAsync<JsonDocument>(answered, HttpStatusCode.OK);
        Assert.Equal("Answered", answeredBody.RootElement.GetProperty("status").GetString());
        Assert.Equal(assistantId, answeredBody.RootElement.GetProperty("answeredBy").GetGuid());
        Assert.Contains("settled payment", answeredBody.RootElement.GetProperty("answer").GetString(), StringComparison.Ordinal);

        // The model saw the revision the reviewer read, the field asked about, and the question itself.
        Assert.Equal(1, model.Calls);
        var sent = Assert.Single(model.LastRequest!.Messages).Text;
        Assert.Contains("Checkout first, refunds later", sent, StringComparison.Ordinal);
        Assert.Contains("\"summary\" field", sent, StringComparison.Ordinal);
        Assert.Contains("Why do refunds wait?", sent, StringComparison.Ordinal);

        // First answer wins: the designing agent can no longer answer it, and asking the assistant again is refused.
        await AssertRefusedAsync(agent, url, 2, new { questionId, answer = "Late" }, -32009, "conflict", "no longer open", "answer_knowledge_question");
        using (var again = await owner.PostAsync(answerPath, null))
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(1, model.Calls);

        // The designing agent sees over MCP that the assistant answered, and what it said.
        using (var listed = await CallToolAsync(agent, url, 3, new { name = "list_knowledge_questions", arguments = new { status = "Answered" } }))
        {
            var mine = Assert.Single(McpJson.Payload(listed.RootElement).GetProperty("questions").EnumerateArray(),
                question => question.GetProperty("id").GetGuid() == questionId);
            Assert.True(mine.GetProperty("answeredByAssistant").GetBoolean());
            Assert.Contains("settled payment", mine.GetProperty("answer").GetString(), StringComparison.Ordinal);
        }

        // It is billed like any other assistant call, under its own purpose.
        using var usage = await ReadOkAsync<JsonDocument>(
            await owner.GetAsync($"/tenants/{tenant}/assistant/usage"), HttpStatusCode.OK);
        Assert.Contains(usage.RootElement.GetProperty("byPurpose").EnumerateArray(),
            line => line.GetProperty("key").GetString() == "knowledge-question" && line.GetProperty("calls").GetInt32() == 1);

        // A question nobody asked for this item is not found.
        using (var missing = await owner.PostAsync($"{itemPath}/{Guid.NewGuid()}/assistant-answer", null))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Agents_and_Studio_read_one_template_and_new_items_use_its_version_with_facets()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);

        // An agent reads the template: what the type is for, fields with help, facets, readiness and a valid example.
        using var templateDoc = await CallToolAsync(agent, url, 1, new { name = "get_template", arguments = new { typeId = "requirements.functional" } });
        var template = McpJson.Payload(templateDoc.RootElement);
        Assert.Equal("Functional requirement", template.GetProperty("name").GetString());
        Assert.Equal("1.1", template.GetProperty("schemaVersion").GetString());
        Assert.False(string.IsNullOrWhiteSpace(template.GetProperty("notFor").GetString()));
        var fields = template.GetProperty("fields").EnumerateArray().ToArray();
        var criteria = fields.Single(f => f.GetProperty("name").GetString() == "acceptanceCriteria");
        Assert.True(criteria.GetProperty("required").GetBoolean());
        Assert.Equal("table", criteria.GetProperty("input").GetString());
        Assert.Contains(fields, f => f.GetProperty("name").GetString() == "errorCases" && !f.GetProperty("required").GetBoolean());
        Assert.Contains(template.GetProperty("facets").EnumerateArray(), f => f.GetProperty("name").GetString() == "priority");
        Assert.NotEmpty(template.GetProperty("readyToBuild").EnumerateArray());
        Assert.Contains(template.GetProperty("typicalRelations").EnumerateArray(), r =>
            r.GetProperty("code").GetString() == "verifies" && r.GetProperty("phrase").GetString() == "is verified by");
        Assert.True(template.GetProperty("contentSchema").GetProperty("properties").TryGetProperty("facets", out _));
        var example = template.GetProperty("example").GetRawText();

        await AssertRefusedAsync(agent, url, 2, new { typeId = "no.such.type" }, -32004, "not-found", "Templates exist for", "get_template");

        // list_schemas keeps 1.0 for existing items but marks 1.1 as the version for new ones.
        using var schemasDoc = await CallToolAsync(agent, url, 3, new { name = "list_schemas", arguments = new { } });
        var listed = McpJson.Payload(schemasDoc.RootElement);
        var functional = listed.GetProperty("schemas").EnumerateArray()
            .Where(s => s.GetProperty("typeId").GetString() == "requirements.functional").ToArray();
        Assert.False(functional.Single(s => s.GetProperty("schemaVersion").GetString() == "1.0").GetProperty("isLatest").GetBoolean());
        var latest = functional.Single(s => s.GetProperty("schemaVersion").GetString() == "1.1");
        Assert.True(latest.GetProperty("isLatest").GetBoolean());
        Assert.Contains("errorCases", latest.GetProperty("exampleContent").GetString(), StringComparison.Ordinal);

        // The listing stays readable: a templated type points to its template instead of repeating its long schema.
        Assert.Equal("devweave://templates/requirements.functional", latest.GetProperty("template").GetString());
        Assert.Equal(JsonValueKind.Null, latest.GetProperty("contentSchema").ValueKind);
        var type = listed.GetProperty("knowledgeTypes").EnumerateArray().Single(t => t.GetProperty("typeId").GetString() == "requirements.functional");
        Assert.Equal("Functional requirement", type.GetProperty("name").GetString());
        Assert.Equal("1.1", type.GetProperty("latestSchemaVersion").GetString());

        // Studio reads the same templates over REST, and discovery marks the version to offer.
        using var all = await ReadOkAsync<JsonDocument>(await owner.GetAsync("/schemas/templates"), HttpStatusCode.OK);
        Assert.Equal(KnowledgeTemplates.All.Count, all.RootElement.GetArrayLength());
        using (var one = await owner.GetAsync("/schemas/templates/requirements.functional"))
            Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        using (var none = await owner.GetAsync("/schemas/templates/no.such.type"))
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        using var discovered = await ReadOkAsync<JsonDocument>(await owner.GetAsync("/schemas/discover"), HttpStatusCode.OK);
        Assert.Contains(discovered.RootElement.EnumerateArray(), s =>
            s.GetProperty("namespace").GetString() == "requirements.functional" &&
            s.GetProperty("version").GetString() == "1.1" && s.GetProperty("isLatest").GetBoolean());

        // A new item on 1.1 takes the worked example with its facets; a facet outside its choices is refused.
        var tenant = seed.Tenant.Id.Value;
        using var created = await owner.PostAsJsonAsync($"/tenants/{tenant}/projects/{seed.Project.Id.Value}/knowledge",
            new CreateKnowledgeItemRequest($"REQ-{Guid.NewGuid():N}"[..12], "Order a custom cake", Classification.Internal,
                RepresentationKind.StructuredData, "requirements.functional", "1.1", seed.Owner.Id.Value), JsonOptions);
        var itemId = (await ReadOkAsync<JsonDocument>(created, HttpStatusCode.Created)).RootElement.GetProperty("id").GetGuid();
        using (var bad = await owner.PostAsJsonAsync($"/tenants/{tenant}/knowledge/{itemId}/revisions",
                   new AddRevisionRequest(0, "1.1", example.Replace("\"must\"", "\"urgent\"", StringComparison.Ordinal),
                       seed.Owner.Id.Value, "First draft", null, null), JsonOptions))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        using (var good = await owner.PostAsJsonAsync($"/tenants/{tenant}/knowledge/{itemId}/revisions",
                   new AddRevisionRequest(0, "1.1", example, seed.Owner.Id.Value, "First draft", null, null), JsonOptions))
            Assert.Equal(HttpStatusCode.Created, good.StatusCode);
    }

    [Fact]
    public async Task An_agent_describes_an_application_with_every_core_type_and_the_owner_approves_it()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var s = Guid.NewGuid().ToString("N")[..6];

        // Each item is its template's worked example, under the version list_schemas marks as the one to use.
        var core = KnowledgeTemplates.All.Except(KnowledgeTemplates.Enriched).ToList();
        using var schemas = await CallToolAsync(agent, url, 1, new { name = "list_schemas", arguments = new { } });
        var latest = McpJson.Payload(schemas.RootElement).GetProperty("schemas").EnumerateArray()
            .Where(schema => schema.GetProperty("isLatest").GetBoolean())
            .ToDictionary(schema => schema.GetProperty("typeId").GetString()!, schema => schema.GetProperty("schemaVersion").GetString()!);
        Assert.All(core, template => Assert.Equal(template.Version, latest[template.TypeId]));

        (string From, string Code, string To)[] relations =
        [
            ("FLOW", "serves", "PER"), ("PER", "holds", "ROLE"), ("ROLE", "grants", "SCR"), ("SCR", "triggers", "FLOW"), ("SCR", "reads", "ENT"),
            ("FLOW", "writes", "ENT"), ("FLOW", "emits", "EVT"), ("DS", "stores", "ENT"), ("DS", "runs_on", "NODE"), ("DS", "flows_to", "EXT"),
            ("SCR", "satisfies", "RULE"), ("RULE", "governs", "FLOW"), ("TC", "verifies", "RULE"), ("EVT", "triggers", "SM"), ("SCR", "contributes_to", "VIS"),
        ];

        // A relation the rules refuse is answered with the ones that would work.
        await AssertRefusedAsync(agent, url, 20, new
        {
            idempotencyKey = $"core-types-refused-{s}",
            requireEmptyProject = true,
            knowledge = core.Where(template => template.KeyPrefix is "VIS" or "TC" or "RULE").Select(template => new
            {
                @ref = template.KeyPrefix, key = $"{template.KeyPrefix}-{s}", title = template.Name, typeId = template.TypeId,
                schemaVersion = template.Version, classification = "Internal", representationKind = "StructuredData",
                content = template.Example.Trim(), reason = "Describe the cake shop",
            }).ToArray(),
            outline = new object[]
            {
                new { itemRef = "VIS", parentRef = (string?)null, position = 0 },
                new { itemRef = "TC", parentRef = "VIS", position = 0 },
                new { itemRef = "RULE", parentRef = "VIS", position = 1 },
            },
            relations = new object[] { new { sourceRef = "TC", targetRef = "RULE", relationTypeCode = "validates" } },
        }, -32602, "invalid", "Allowed in this direction: verifies,", "propose_initial_plan");

        using var plan = await CallToolAsync(agent, url, 2, new
        {
            name = "propose_initial_plan",
            arguments = new
            {
                idempotencyKey = $"core-types-{s}",
                requireEmptyProject = true,
                knowledge = core.Select(template => new
                {
                    @ref = template.KeyPrefix, key = $"{template.KeyPrefix}-{s}", title = template.Name, typeId = template.TypeId,
                    schemaVersion = template.Version, classification = "Internal", representationKind = "StructuredData",
                    content = template.Example.Trim(), reason = "Describe the cake shop",
                }).ToArray(),
                outline = core.Select((template, index) => new
                {
                    itemRef = template.KeyPrefix, parentRef = template.KeyPrefix == "VIS" ? null : "VIS", position = index,
                }).ToArray(),
                relations = relations.Select(r => new { sourceRef = r.From, targetRef = r.To, relationTypeCode = r.Code }).ToArray(),
            },
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var items = await db.KnowledgeItems.Where(item => item.ProjectId == seed.Project.Id).ToListAsync();
        Assert.Equal(core.Select(template => template.TypeId).Order(StringComparer.Ordinal), items.Select(item => item.TypeId).Order(StringComparer.Ordinal));
        Assert.All(items, item => Assert.NotNull(item.CurrentRevisionId));
        Assert.Equal(
            relations.Select(r => r.Code).Order(StringComparer.Ordinal),
            (await db.Relationships.Where(edge => edge.ProjectId == seed.Project.Id).Select(edge => edge.RelationTypeCode).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_DevWeave_assistant_answers_with_the_items_neighbourhood_but_never_sees_content_above_its_limit()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        var s = Guid.NewGuid().ToString("N")[..8];
        object Item(string @ref, string key, string summary, string? title = null) => new
        {
            @ref, key = $"{key}-{s}", title = title ?? summary, typeId = "doc.note", schemaVersion = "1.0", classification = "Internal",
            representationKind = "Text", content = $$"""{"summary":"{{summary}}"}""", reason = "Design the shop",
        };
        using var plan = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = new
            {
                idempotencyKey = $"neighbourhood-{s}",
                requireEmptyProject = true,
                knowledge = new[]
                {
                    Item("shop", "SHOP", "Cake shop online ordering"),
                    Item("req", "PAY", "Checkout first, refunds later"),
                    Item("delivery", "DELIVERY", "Delivery slots for collection"),
                    Item("form", "FORM", "Card payment form"),
                    Item("ledger", "LEDGER", "Each payment is a settled ledger entry"),
                    Item("faq", "FAQ", "Customers ask how refunds work", title: "Help page"),
                },
                // Kept in an order the importer can attach: it places roots, then every other node by position.
                outline = new object[]
                {
                    new { itemRef = "shop", parentRef = (string?)null, position = 0 },
                    new { itemRef = "req", parentRef = "shop", position = 0 },
                    new { itemRef = "form", parentRef = "req", position = 0 },
                    new { itemRef = "faq", parentRef = "form", position = 0 },
                    new { itemRef = "delivery", parentRef = "shop", position = 1 },
                    new { itemRef = "ledger", parentRef = "shop", position = 2 },
                },
                relations = new object[] { new { sourceRef = "req", targetRef = "ledger", relationTypeCode = "depends_on" } },
                milestones = Array.Empty<object>(),
                workItems = new object[]
                {
                    new
                    {
                        @ref = "w1", key = $"W-{s}", title = "Build the card checkout", description = "Card form and confirmation email",
                        milestoneRef = (string?)null, priority = "High", dependsOnRefs = Array.Empty<string>(),
                    },
                },
                workLinks = new object[] { new { workItemRef = "w1", knowledgeRef = "req" } },
            },
        });
        await ApproveImportAsync(seed, McpJson.Payload(plan.RootElement).GetProperty("id").GetGuid());

        var tenant = seed.Tenant.Id.Value;
        var project = seed.Project.Id.Value;
        Guid reqId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            reqId = (await db.KnowledgeItems.SingleAsync(i => i.ProjectId == seed.Project.Id && i.Key == $"PAY-{s}")).Id.Value;
            var workspaceOwner = Membership.Invite(seed.Tenant.Id, seed.Owner.Id, MembershipRole.Owner);
            workspaceOwner.Activate();
            db.Add(workspaceOwner);
            await db.SaveChangesAsync();
        }

        // A person relates the item to something Confidential, which the assistant (limited to Internal) must not see.
        using var secretCreated = await owner.PostAsJsonAsync($"/tenants/{tenant}/projects/{project}/knowledge",
            new CreateKnowledgeItemRequest($"SECRET-{s}", "Refund fraud rules", Classification.Confidential, RepresentationKind.Text,
                "doc.note", "1.0", seed.Owner.Id.Value), JsonOptions);
        var secretId = (await ReadOkAsync<JsonDocument>(secretCreated, HttpStatusCode.Created)).RootElement.GetProperty("id").GetGuid();
        using (var secretRevision = await owner.PostAsJsonAsync($"/tenants/{tenant}/knowledge/{secretId}/revisions",
                   new AddRevisionRequest(0, "1.0", """{"summary":"Block refunds above 500 for new accounts"}""", seed.Owner.Id.Value, "Fraud rules", null, null), JsonOptions))
            Assert.Equal(HttpStatusCode.Created, secretRevision.StatusCode);
        using (var related = await owner.PostAsJsonAsync($"/tenants/{tenant}/projects/{project}/relationships",
                   new { sourceItemId = reqId, targetItemId = secretId, relationTypeCode = "references", createdBy = seed.Owner.Id.Value }, JsonOptions))
            Assert.Equal(HttpStatusCode.Created, related.StatusCode);

        using (var on = await owner.PutAsJsonAsync($"/tenants/{tenant}/assistant/settings", new
               {
                   enabled = true, maxClassification = "Internal", monthlyBudgetUsd = 5m, dailyLimitPerPersonUsd = (decimal?)null,
                   atLimit = "Stop", requireSecondApprover = false,
               }, JsonOptions))
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);

        var itemPath = $"/tenants/{tenant}/knowledge/{reqId}/questions";
        using var asked = await owner.PostAsJsonAsync(itemPath, new { text = "Why do refunds wait, and what does that depend on?" }, JsonOptions);
        var questionId = (await ReadOkAsync<JsonDocument>(asked, HttpStatusCode.Created)).RootElement.GetProperty("id").GetGuid();

        var model = _factory.Services.GetRequiredService<FakeAssistantModel>();
        model.Reset();
        model.NextText = "Refunds wait because they depend on LEDGER: a refund reverses a settled ledger entry.";
        using (var answered = await owner.PostAsync($"{itemPath}/{questionId}/assistant-answer", null))
            Assert.Equal(HttpStatusCode.OK, answered.StatusCode);

        var sent = Assert.Single(model.LastRequest!.Messages).Text;
        Assert.Contains("Checkout first, refunds later", sent, StringComparison.Ordinal);       // the item itself
        Assert.Contains("Part of SHOP-", sent, StringComparison.Ordinal);                         // its parent
        Assert.Contains("Cake shop online ordering", sent, StringComparison.Ordinal);
        Assert.Contains("Broken down into FORM-", sent, StringComparison.Ordinal);                // its child
        Assert.Contains("Card payment form", sent, StringComparison.Ordinal);
        Assert.Contains($"DELIVERY-{s}", sent, StringComparison.Ordinal);                         // a sibling, by name
        Assert.Contains("This item depends on LEDGER-", sent, StringComparison.Ordinal);          // a related item
        Assert.Contains("Each payment is a settled ledger entry", sent, StringComparison.Ordinal);
        Assert.Contains("Build the card checkout", sent, StringComparison.Ordinal);               // linked work
        Assert.Contains("## Other items that mention", sent, StringComparison.Ordinal);           // found by search,
        Assert.Contains("Customers ask how refunds work", sent, StringComparison.Ordinal);        // though not nearby
        Assert.DoesNotContain("Refund fraud rules", sent, StringComparison.Ordinal);              // above the limit
        Assert.DoesNotContain("Block refunds above 500", sent, StringComparison.Ordinal);
        Assert.DoesNotContain($"SECRET-{s}", sent, StringComparison.Ordinal);
        Assert.Contains("1 connected item(s) are above the classification limit", sent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Changing_a_requirement_leaves_the_work_link_on_the_previous_revision()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var url = McpUrl(seed);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var proposed = await CallToolAsync(agent, url, 1, new
        {
            name = "propose_initial_plan",
            arguments = DesignGraph(
                suffix,
                new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
                """{"context":"Checkout","decision":"Use the ledger"}""",
                """{"description":"Checkout","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay"}]}"""),
        });
        await ApproveImportAsync(seed, McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid());

        using var outline = await CallToolAsync(agent, url, 2, new { name = "read_plan_outline", arguments = new { } });
        var link = Assert.Single(McpJson.Payload(outline.RootElement).GetProperty("links").EnumerateArray());
        var pinnedRevisionId = link.GetProperty("revisionId").GetGuid();
        var requirementId = link.GetProperty("knowledgeItemId").GetGuid();

        using var listed = await agent.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 3, McpMethods.ListTools, new { }));
        using var listedDoc = await listed.Content.ReadFromJsonAsync<JsonDocument>();
        var names = listedDoc!.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToHashSet();
        Assert.DoesNotContain("add_revision", names);
        Assert.DoesNotContain("revise_requirement", names);
        await AssertRefusedAsync(agent, url, 4, new { knowledgeItemId = requirementId }, -32601, "unknown-tool", "Unknown tool", "add_revision");

        using var revised = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/knowledge/{requirementId}/revisions",
            new AddRevisionRequest(
                1, "1.0",
                """{"description":"Checkout revised","acceptanceCriteria":[{"id":"AC-1","statement":"The buyer can pay by card"}]}""",
                seed.Owner.Id.Value, "Tighten checkout", null, null),
            JsonOptions);
        var revision = await ReadOkAsync<KnowledgeRevisionResponse>(revised, HttpStatusCode.Created);
        Assert.NotEqual(pinnedRevisionId, revision.Id);

        using var staleApproval = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/knowledge/{requirementId}/approve",
            new ReviewRevisionRequest(pinnedRevisionId, "Old text"));
        Assert.Equal(HttpStatusCode.Conflict, staleApproval.StatusCode);

        using var stillPinned = await CallToolAsync(agent, url, 5, new { name = "read_plan_outline", arguments = new { } });
        Assert.Equal(pinnedRevisionId, Assert.Single(McpJson.Payload(stillPinned.RootElement).GetProperty("links").EnumerateArray()).GetProperty("revisionId").GetGuid());

        await AssertRefusedAsync(agent, url, 6, new
        {
            parentItemId = requirementId,
            key = "checkout-child",
            title = "Checkout child",
            typeId = "requirements.functional",
            rationale = "Split the revised requirement",
        }, -32009, "conflict", "human-reviewed", "propose_plan_expansion");

        using var approved = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/knowledge/{requirementId}/approve",
            new ReviewRevisionRequest(revision.Id, "Reviewed the revision"));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        using var expansion = await CallToolAsync(agent, url, 7, new
        {
            name = "propose_plan_expansion",
            arguments = new
            {
                parentItemId = requirementId,
                key = "checkout-child",
                title = "Checkout child",
                typeId = "requirements.functional",
                rationale = "Split the revised requirement",
            },
        });
        Assert.Equal("Proposed", McpJson.Payload(expansion.RootElement).GetProperty("status").GetString());

        using var after = _factory.Services.CreateScope();
        var db = after.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var requirement = await db.KnowledgeItems.SingleAsync(item => item.Id == new KnowledgeItemId(requirementId));
        Assert.Equal(revision.Id, requirement.CurrentRevisionId!.Value);
        Assert.Equal(2, await db.KnowledgeRevisions.CountAsync(row => row.KnowledgeItemId == requirement.Id));
        Assert.Equal(pinnedRevisionId, Assert.Single(await db.PlanWorkLinks.Where(row => row.ProjectId == seed.Project.Id).ToListAsync()).RevisionId.Value);

        // The two plan items plus the unreviewed draft the expansion proposal came with.
        Assert.Equal(3, await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
        var draftItem = await db.KnowledgeItems.SingleAsync(item => item.ProjectId == seed.Project.Id && item.Key == "checkout-child");
        Assert.Equal(InfoState.Proposed, draftItem.State);
    }

    [Fact]
    public async Task An_existing_knowledge_key_blocks_import_while_the_outline_stays_empty()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var created = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/knowledge",
            new CreateKnowledgeItemRequest("nextshop.overview", "Overview", Classification.Internal, RepresentationKind.Text, "doc.note", "1.0", seed.Owner.Id.Value),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var bundle = Core(
            $"orphan-{Guid.NewGuid():N}",
            new[] { Note("root", key: "nextshop.overview") },
            new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } });
        await AssertRefusedAsync(agent, McpUrl(seed), 1, bundle, -32009, "conflict", "nextshop.overview");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.Equal(0, await db.PlanOutlineNodes.CountAsync(node => node.ProjectId == seed.Project.Id));
        Assert.Equal(1, await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
        Assert.Equal(0, await db.InitialPlanProposals.CountAsync(row => row.ProjectId == seed.Project.Id));
    }

    [Fact]
    public async Task A_second_import_cannot_add_another_outline_root()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var outline = new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } };
        var first = Core($"root-{Guid.NewGuid():N}", new[] { Note("root", content: """{"summary":"Checkout"}""") }, outline);
        using var proposed = await CallToolAsync(agent, url, 1, new { name = "propose_initial_plan", arguments = first });
        await ApproveImportAsync(seed, McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid());

        var second = Core(
            $"child-{Guid.NewGuid():N}",
            new[] { Note("root", content: """{"summary":"Billing"}""") },
            outline,
            requireEmptyProject: false);
        using var appended = await CallToolAsync(agent, url, 2, new { name = "propose_initial_plan", arguments = second });
        var proposalId = McpJson.Payload(appended.RootElement).GetProperty("id").GetGuid();
        Assert.Equal("Proposed", McpJson.Payload(appended.RootElement).GetProperty("status").GetString());

        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var approve = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}/approve",
            new DecideInitialPlanProposalRequest("Append"));
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        Assert.Contains("one outline root", await approve.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.Equal(1, await db.PlanOutlineNodes.CountAsync(node => node.ProjectId == seed.Project.Id));
        Assert.Equal(1, await db.KnowledgeItems.CountAsync(item => item.ProjectId == seed.Project.Id));
        var decided = await db.InitialPlanProposals.SingleAsync(row => row.Id == new InitialPlanProposalId(proposalId));
        Assert.Equal(InitialPlanProposalStatus.Proposed, decided.Status);
        var original = Assert.Single(await db.KnowledgeRevisions.Where(row => row.TenantId == seed.Tenant.Id && row.RevisionNumber == 1).ToListAsync(),
            row => row.Content.Contains("Checkout", StringComparison.Ordinal));
        Assert.Contains("Checkout", original.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stale_work_report_version_is_refused()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var bundle = Core($"version-{Guid.NewGuid():N}", new[] { Note("root") },
            new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } },
            workItems: new object[]
            {
                new
                {
                    @ref = "w1",
                    key = $"W-{Guid.NewGuid():N}"[..12],
                    title = "Deliver checkout",
                    description = "Ship the slice",
                    milestoneRef = (string?)null,
                    priority = "Normal",
                    dependsOnRefs = Array.Empty<string>(),
                },
            });
        using var proposed = await CallToolAsync(agent, url, 1, new { name = "propose_initial_plan", arguments = bundle });
        await ApproveImportAsync(seed, McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid());

        using var listed = await CallToolAsync(agent, url, 2, new { name = "list_work_items", arguments = new { } });
        var item = Assert.Single(McpJson.Payload(listed.RootElement).GetProperty("workItems").EnumerateArray());
        var version = item.GetProperty("version").GetInt32();
        var key = item.GetProperty("key").GetString();
        Assert.Equal("NotStarted", item.GetProperty("reportedState").GetString());

        await AssertRefusedAsync(agent, url, 3, new
        {
            key,
            state = "done",
            reason = "Already built",
            expectedVersion = version + 5,
        }, -32009, "conflict", "version", "report_work_item");

        using var reported = await CallToolAsync(agent, url, 4, new
        {
            name = "report_work_item",
            arguments = new { key, state = "InProgress", reason = "Part of the slice exists", expectedVersion = version },
        });
        var partial = McpJson.Payload(reported.RootElement).GetProperty("item");
        Assert.Equal("InProgress", partial.GetProperty("reportedState").GetString());
        Assert.Equal("Unverified", partial.GetProperty("verificationState").GetString());
        Assert.Equal(version + 1, partial.GetProperty("version").GetInt32());

        using var done = await CallToolAsync(agent, url, 5, new
        {
            name = "report_work_item",
            arguments = new { key, state = "done", reason = "Slice is in git", expectedVersion = partial.GetProperty("version").GetInt32() },
        });
        Assert.Equal("Completed", McpJson.Payload(done.RootElement).GetProperty("item").GetProperty("reportedState").GetString());
    }

    [Fact]
    public async Task A_done_status_on_import_stays_unstarted_until_a_later_report()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var agent = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, seed.Planner.Id.Value);
        var url = McpUrl(seed);
        var builtKey = $"B-{Guid.NewGuid():N}"[..12];
        var openKey = $"O-{Guid.NewGuid():N}"[..12];
        var bundle = Core($"mix-{Guid.NewGuid():N}", new[] { Note("root") },
            new object[] { new { itemRef = "root", parentRef = (string?)null, position = 0 } },
            workItems: new object[]
            {
                new
                {
                    @ref = "built",
                    key = builtKey,
                    title = "Checkout already in git",
                    description = "Existing slice",
                    milestoneRef = (string?)null,
                    priority = "Normal",
                    dependsOnRefs = Array.Empty<string>(),
                    status = "Done",
                },
                new
                {
                    @ref = "open",
                    key = openKey,
                    title = "Billing still to build",
                    description = "Unstarted slice",
                    milestoneRef = (string?)null,
                    priority = "Normal",
                    dependsOnRefs = Array.Empty<string>(),
                },
            });
        using var proposed = await CallToolAsync(agent, url, 1, new { name = "propose_initial_plan", arguments = bundle });
        await ApproveImportAsync(seed, McpJson.Payload(proposed.RootElement).GetProperty("id").GetGuid());

        using var listed = await CallToolAsync(agent, url, 2, new { name = "list_work_items", arguments = new { } });
        var items = McpJson.Payload(listed.RootElement).GetProperty("workItems").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        foreach (var item in items)
        {
            Assert.Equal("Planned", item.GetProperty("plannedState").GetString());
            Assert.Equal("NotStarted", item.GetProperty("reportedState").GetString());
            Assert.Equal("Unverified", item.GetProperty("verificationState").GetString());
            Assert.Equal("Pending", item.GetProperty("approvalState").GetString());
        }

        var built = items.Single(item => item.GetProperty("key").GetString() == builtKey);
        using var reported = await CallToolAsync(agent, url, 3, new
        {
            name = "report_work_item",
            arguments = new
            {
                key = builtKey,
                state = "done",
                reason = "That slice is already in git",
                expectedVersion = built.GetProperty("version").GetInt32(),
            },
        });
        Assert.Equal("Completed", McpJson.Payload(reported.RootElement).GetProperty("item").GetProperty("reportedState").GetString());
        Assert.Equal("Unverified", McpJson.Payload(reported.RootElement).GetProperty("item").GetProperty("verificationState").GetString());

        using var metricsCall = await CallToolAsync(agent, url, 4, new { name = "get_project_metrics", arguments = new { } });
        var metrics = McpJson.Payload(metricsCall.RootElement).GetProperty("metrics");
        JsonElement Metric(string key) => metrics.EnumerateArray().Single(row => row.GetProperty("key").GetString() == key);

        var estimate = Metric("work.completion_estimate");
        Assert.Equal(0.5m, estimate.GetProperty("value").GetDecimal());
        Assert.True(estimate.GetProperty("isEstimate").GetBoolean());
        Assert.Equal(1m, Metric("work.reported_completed_count").GetProperty("value").GetDecimal());

        var backed = Metric("closedloop.evidence_backed_completion");
        Assert.Equal(0m, backed.GetProperty("value").GetDecimal());
        Assert.False(backed.GetProperty("isEstimate").GetBoolean());
        Assert.Contains("Numerator 0, denominator 1", backed.GetProperty("includedPopulation").GetString(), StringComparison.Ordinal);

        using var after = await CallToolAsync(agent, url, 5, new { name = "list_work_items", arguments = new { } });
        var remaining = McpJson.Payload(after.RootElement).GetProperty("workItems").EnumerateArray()
            .Single(item => item.GetProperty("key").GetString() == openKey);
        Assert.Equal("NotStarted", remaining.GetProperty("reportedState").GetString());
    }

    [Fact]
    public async Task Agent_proposer_cannot_approve_plan_import()
    {
        var seed = await SeedAsync(planning: true, execution: false);
        using var scope = _factory.Services.CreateScope();
        var import = scope.ServiceProvider.GetRequiredService<Application.Planning.PlanImportService>();
        var proposal = await import.ProposeAsync(seed.Tenant.Id, seed.Project.Id, seed.Planner.Id,
            ToContract(MinimalPlan($"self-{Guid.NewGuid():N}")), CancellationToken.None);

        await Assert.ThrowsAsync<UnauthorizedTenantException>(() =>
            import.ApproveAsync(seed.Tenant.Id, seed.Project.Id, seed.Planner.Id, proposal.Id, null, CancellationToken.None));
    }

    private async Task<Seed> SeedAsync(bool planning, bool execution)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var tenant = Tenant.Create($"Import {Guid.NewGuid():N}");
        var owner = Principal.Create(tenant.Id, $"owner-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var planner = Principal.Create(tenant.Id, $"planner-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
        var executor = Principal.Create(tenant.Id, $"executor-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
        var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
        var project = Project.Create(tenant.Id, "App", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        db.AddRange(tenant, owner, planner, executor, profile, project);
        db.Add(ProjectMembership.Grant(tenant.Id, project.Id, owner.Id, ProjectRole.Owner));

        var schema = SchemaDefinition.Create("doc.note", "1.0", "platform", "Note", "{\"type\":\"object\"}");
        schema.Publish();
        if (!await db.SchemaDefinitions.AnyAsync(s => s.Namespace == "doc.note" && s.Version == "1.0"))
            db.Add(schema);

        void Grant(Principal agent, params AgentCapability[] capabilities)
        {
            db.Add(ProjectMembership.Grant(tenant.Id, project.Id, agent.Id, ProjectRole.Member));
            db.Add(AgentCredential.Issue(tenant.Id, agent.Id, "test", "hashed-test-secret", null));
            foreach (var capability in capabilities)
            {
                var grant = AgentGrant.Propose(tenant.Id, project.Id, agent.Id, capability, null, Classification.Internal);
                grant.Approve(owner.Id);
                db.Add(grant);
            }
        }

        if (planning)
            Grant(planner, AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge);
        if (execution)
            Grant(executor, AgentCapability.ReadKnowledge, AgentCapability.ExecuteWorkflow, AgentCapability.AssembleContext);

        await db.SaveChangesAsync();
        return new Seed(tenant, project, owner, planner, executor);
    }

    private static string McpUrl(Seed seed) =>
        $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";

    private async Task ApproveImportAsync(Seed seed, Guid proposalId)
    {
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var approve = await owner.PostAsJsonAsync(
            $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan-import-proposals/{proposalId}/approve",
            new DecideInitialPlanProposalRequest("Looks good"));
        if (approve.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"{(int)approve.StatusCode} {await approve.Content.ReadAsStringAsync()}");
    }

    private static async Task<JsonDocument> CallToolAsync(HttpClient client, string url, int id, object parameters)
    {
        using var response = await client.PostAsJsonAsync(url, new JsonRpcRequest("2.0", id, McpMethods.CallTool, parameters));
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
    }

    private static async Task AssertRefusedAsync(
        HttpClient client,
        string url,
        int id,
        object arguments,
        int code,
        string kind,
        string message,
        string tool = "propose_initial_plan")
    {
        using var document = await CallToolAsync(client, url, id, new { name = tool, arguments });
        var error = document.RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetInt32());
        Assert.Equal(kind, error.GetProperty("data").GetProperty("kind").GetString());
        Assert.Contains(message, error.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<T> ReadOkAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
            throw new HttpRequestException($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static object DesignGraph(string suffix, DateTimeOffset due, string decision, string requirement, string relation = "satisfies") => new
    {
        idempotencyKey = $"design-{suffix}",
        requireEmptyProject = true,
        knowledge = new object[]
        {
            new
            {
                @ref = "adr",
                key = $"ADR-{suffix}",
                title = "Checkout decision",
                typeId = "architecture.decision",
                schemaVersion = "1.0",
                classification = "Internal",
                representationKind = "StructuredData",
                content = decision,
                reason = "Record the checkout decision",
            },
            new
            {
                @ref = "req",
                key = $"FR-{suffix}",
                title = "Checkout",
                typeId = "requirements.functional",
                schemaVersion = "1.0",
                classification = "Internal",
                representationKind = "StructuredData",
                content = requirement,
                reason = "Record the checkout requirement",
            },
        },
        outline = new object[]
        {
            new { itemRef = "adr", parentRef = (string?)null, position = 0 },
            new { itemRef = "req", parentRef = "adr", position = 0 },
        },
        relations = new object[]
        {
            new { sourceRef = "adr", targetRef = "req", relationTypeCode = relation },
        },
        milestones = new object[]
        {
            new { @ref = "m1", key = $"M-{suffix}", title = "Checkout release", dueAt = due },
        },
        workItems = new object[]
        {
            new
            {
                @ref = "w1",
                key = $"W1-{suffix}",
                title = "Deliver checkout",
                description = "Ship the ledger path",
                milestoneRef = "m1",
                priority = "High",
                dependsOnRefs = Array.Empty<string>(),
            },
            new
            {
                @ref = "w2",
                key = $"W2-{suffix}",
                title = "Review checkout",
                description = "Review the ledger path",
                milestoneRef = (string?)null,
                priority = "Normal",
                dependsOnRefs = new[] { "w1" },
            },
        },
        workLinks = new object[]
        {
            new { workItemRef = "w1", knowledgeRef = "req" },
        },
    };

    private static object Note(
        string @ref,
        string typeId = "doc.note",
        string schemaVersion = "1.0",
        string content = """{"summary":"Checkout"}""",
        string classification = "Internal",
        string representationKind = "Text",
        string? key = null) => new
    {
        @ref,
        key = key ?? $"k-{Guid.NewGuid():N}"[..16],
        title = "Checkout",
        typeId,
        schemaVersion,
        classification,
        representationKind,
        content,
        reason = "Design coverage",
    };

    private static object Core(
        string idempotencyKey,
        object[] knowledge,
        object[] outline,
        object[]? relations = null,
        object[]? milestones = null,
        object[]? workItems = null,
        bool requireEmptyProject = true) => new
    {
        idempotencyKey,
        requireEmptyProject,
        knowledge,
        outline,
        relations = relations ?? Array.Empty<object>(),
        milestones = milestones ?? Array.Empty<object>(),
        workItems = workItems ?? Array.Empty<object>(),
        workLinks = Array.Empty<object>(),
    };

    private static object MinimalPlan(string idempotencyKey) => new
    {
        idempotencyKey,
        requireEmptyProject = true,
        knowledge = new object[]
        {
            new
            {
                @ref = "root",
                key = $"goal-{Guid.NewGuid():N}"[..20],
                title = "Application goal",
                typeId = "doc.note",
                schemaVersion = "1.0",
                classification = "Internal",
                representationKind = "Text",
                content = "{\"summary\":\"Build the demo\"}",
                reason = "Bootstrap from desktop agent",
            },
            new
            {
                @ref = "req1",
                key = $"req-{Guid.NewGuid():N}"[..20],
                title = "First requirement",
                typeId = "doc.note",
                schemaVersion = "1.0",
                classification = "Internal",
                representationKind = "Text",
                content = "{\"summary\":\"Users can sign in\"}",
                reason = "Captured from existing app",
            },
        },
        outline = new object[]
        {
            new { itemRef = "root", parentRef = (string?)null, position = 0 },
            new { itemRef = "req1", parentRef = "root", position = 0 },
        },
        relations = Array.Empty<object>(),
        milestones = Array.Empty<object>(),
        workItems = new object[]
        {
            new
            {
                @ref = "w1",
                key = $"work-{Guid.NewGuid():N}"[..20],
                title = "Implement sign-in",
                description = "Deliver auth",
                milestoneRef = (string?)null,
                priority = "Normal",
                dependsOnRefs = Array.Empty<string>(),
            },
        },
        workLinks = new object[]
        {
            new { workItemRef = "w1", knowledgeRef = "req1" },
        },
        codebaseTargets = new object[]
        {
            new
            {
                @ref = "repo1",
                provider = "github",
                repositoryId = "https://github.com/acme/checkout.git",
                targetBranch = "main",
                baseCommitSha = "abc1234",
                reason = "Local origin remote",
            },
        },
    };

    private static InitialPlanProposalV1 ToContract(object bundle) =>
        JsonSerializer.Deserialize<InitialPlanProposalV1>(
            JsonSerializer.Serialize(bundle),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private sealed record Seed(Tenant Tenant, Project Project, Principal Owner, Principal Planner, Principal Executor);
}
