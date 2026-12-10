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
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// An agent reaches the coordination REST routes only with an active grant on that project, the same grant
/// the matching MCP tool needs. Before, any agent in the tenant could register repositories, record change
/// sets and queue or decide integrations on any project over REST.
/// </summary>
public sealed class CoordinationAgentGrantIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    private readonly IdentityTestFactory _factory;
    private readonly HttpClient _anon;

    public CoordinationAgentGrantIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
        _anon = _factory.CreateClient();
    }

    [Fact]
    public async Task An_agent_cannot_act_on_a_project_it_holds_no_grant_for()
    {
        var world = await CreateWorldAsync();
        var executorOnOther = _factory.CreateAuthenticatedAgentClient(world.TenantId, world.ExecutorId);
        var other = world.Coordination(world.OtherProjectId);

        var refusals = new[]
        {
            await executorOnOther.GetAsync($"{other}/campaigns"),
            await executorOnOther.GetAsync($"{other}/codebase-targets"),
            await executorOnOther.PostAsJsonAsync($"{other}/codebase-targets",
                new CodebaseTargetDraft("github", "acme/other", "main", "abc1234"), Json),
            await executorOnOther.PostAsJsonAsync($"{other}/change-sets", AnyChangeSet(), Json),
            await executorOnOther.PostAsJsonAsync($"{other}/integration-queue",
                new QueueDraft(Guid.NewGuid(), "queue-other"), Json),
            await executorOnOther.PostAsJsonAsync($"{other}/integration-queue/{Guid.NewGuid()}/decide",
                new { expectedFence = 1L }, Json),
            await executorOnOther.PostAsJsonAsync($"{other}/workspace-refs",
                new WorkspaceDraft(Guid.NewGuid(), "abc1234"), Json),
        };

        foreach (var response in refusals)
        {
            var refusal = await ReadRefusalAsync(response);
            Assert.Empty(refusal.ActiveCapabilities);
            Assert.Contains("for this project", refusal.Error);
        }

        var changeSet = await ReadRefusalAsync(
            await executorOnOther.PostAsJsonAsync($"{other}/change-sets", AnyChangeSet(), Json));
        Assert.Equal("other-project", changeSet.Reason);

        // The repository list on the other project is untouched.
        var owner = _factory.CreateAuthenticatedHumanClient(world.TenantId, world.OwnerId);
        var targets = await owner.GetFromJsonAsync<List<CodebaseTargetView>>($"{other}/codebase-targets", Json);
        Assert.Empty(targets!);

        var stranger = _factory.CreateAuthenticatedAgentClient(world.TenantId, world.StrangerId);
        var notGranted = await ReadRefusalAsync(await stranger.PostAsJsonAsync(
            $"{world.Coordination(world.ProjectId)}/codebase-targets",
            new CodebaseTargetDraft("github", "acme/shop", "main", "abc1234"), Json));
        Assert.Equal("not-granted", notGranted.Reason);
        Assert.Equal(new[] { "WriteKnowledge" }, notGranted.RequiredCapabilities);
        Assert.StartsWith("POST /coordination/codebase-targets requires an active WriteKnowledge grant", notGranted.Error);

        var pending = _factory.CreateAuthenticatedAgentClient(world.TenantId, world.PendingId);
        var pendingRefusal = await ReadRefusalAsync(await pending.PostAsJsonAsync(
            $"{world.Coordination(world.ProjectId)}/change-sets", AnyChangeSet(), Json));
        Assert.Equal("pending-approval", pendingRefusal.Reason);
    }

    [Fact]
    public async Task A_route_needs_the_same_grant_as_its_matching_tool()
    {
        var world = await CreateWorldAsync();
        var coordination = world.Coordination(world.ProjectId);

        // A planning agent (ReadKnowledge + WriteKnowledge) may register and list git pointers, as with
        // register_codebase_target and list_codebase_targets, but cannot do execution work.
        var planner = _factory.CreateAuthenticatedAgentClient(world.TenantId, world.PlannerId);
        var registered = await planner.PostAsJsonAsync($"{coordination}/codebase-targets",
            new CodebaseTargetDraft("github", "acme/shop", "main", "abc1234"), Json);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await planner.GetAsync($"{coordination}/codebase-targets")).StatusCode);

        var changeSet = await ReadRefusalAsync(await planner.PostAsJsonAsync($"{coordination}/change-sets", AnyChangeSet(), Json));
        Assert.Equal("not-granted", changeSet.Reason);
        Assert.Equal(new[] { "ExecuteWorkflow" }, changeSet.RequiredCapabilities);
        Assert.Equal(new[] { "ReadKnowledge", "WriteKnowledge" }, changeSet.ActiveCapabilities);
        Assert.StartsWith("POST /coordination/change-sets requires an active ExecuteWorkflow grant", changeSet.Error);
        await ReadRefusalAsync(await planner.GetAsync($"{coordination}/campaigns"));
        await ReadRefusalAsync(await planner.GetAsync($"{coordination}/channels"));
        await ReadRefusalAsync(await planner.PostAsJsonAsync($"{coordination}/integration-queue",
            new QueueDraft(Guid.NewGuid(), "queue-planner"), Json));

        // An execution agent (ExecuteWorkflow only) does coordination work and reads the pointers, but
        // registering one needs WriteKnowledge, as register_codebase_target does.
        var executor = _factory.CreateAuthenticatedAgentClient(world.TenantId, world.ExecutorId);
        Assert.Equal(HttpStatusCode.OK, (await executor.GetAsync($"{coordination}/campaigns")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await executor.GetAsync($"{coordination}/channels")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await executor.GetAsync($"{coordination}/codebase-targets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await executor.PostAsJsonAsync($"{coordination}/workspace-refs",
            new WorkspaceDraft(Guid.NewGuid(), "abc1234"), Json)).StatusCode);
        // Past the grant check, the route itself decides: there is no such work package.
        Assert.Equal(HttpStatusCode.NotFound,
            (await executor.PostAsJsonAsync($"{coordination}/change-sets", AnyChangeSet(), Json)).StatusCode);

        var register = await ReadRefusalAsync(await executor.PostAsJsonAsync($"{coordination}/codebase-targets",
            new CodebaseTargetDraft("github", "acme/shop", "main", "def5678"), Json));
        Assert.Equal(new[] { "WriteKnowledge" }, register.RequiredCapabilities);
        Assert.Equal(new[] { "ExecuteWorkflow" }, register.ActiveCapabilities);
    }

    [Fact]
    public async Task People_are_not_held_to_agent_grants()
    {
        var world = await CreateWorldAsync();
        var owner = _factory.CreateAuthenticatedHumanClient(world.TenantId, world.OwnerId);

        var registered = await owner.PostAsJsonAsync($"{world.Coordination(world.OtherProjectId)}/codebase-targets",
            new CodebaseTargetDraft("github", "acme/other", "main", "abc1234"), Json);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"{world.Coordination(world.OtherProjectId)}/campaigns")).StatusCode);
    }

    private static ChangeSetDraft AnyChangeSet() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "github:pr/1", "abc1234", ["src/Shop/Cart.cs"]);

    private static async Task<GrantRefusal> ReadRefusalAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<GrantRefusal>(Json))!;
        }
    }

    private sealed record GrantRefusal(
        string Error,
        string Reason,
        string[] RequiredCapabilities,
        string[] ActiveCapabilities,
        string Hint);

    private sealed record World(
        Guid TenantId,
        Guid OwnerId,
        Guid ProjectId,
        Guid OtherProjectId,
        Guid PlannerId,
        Guid ExecutorId,
        Guid PendingId,
        Guid StrangerId)
    {
        public string Coordination(Guid projectId) => $"/tenants/{TenantId}/projects/{projectId}/coordination";
    }

    /// <summary>
    /// One tenant with two projects. On the first project a planning agent holds ReadKnowledge and
    /// WriteKnowledge, an execution agent holds ExecuteWorkflow, and a third agent's ExecuteWorkflow grant
    /// is still waiting for approval. A fourth agent belongs to the tenant with no grant at all.
    /// </summary>
    private async Task<World> CreateWorldAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = await CreateTenantAsync($"Grant Agency {suffix}");
        var owner = await CreatePrincipalAsync(tenant.Id, $"owner-{suffix}@grants.test", PrincipalType.Human, MembershipRole.Owner);
        var profile = await CreateLifecycleProfileAsync(tenant.Id);
        var project = await CreateProjectAsync(tenant.Id, $"shop-{suffix}", profile.Id, owner.Id);
        var other = await CreateProjectAsync(tenant.Id, $"other-{suffix}", profile.Id, owner.Id);

        var planner = await CreatePrincipalAsync(tenant.Id, $"planner-{suffix}@grants.test", PrincipalType.AiAgent, MembershipRole.Member);
        var executor = await CreatePrincipalAsync(tenant.Id, $"executor-{suffix}@grants.test", PrincipalType.AiAgent, MembershipRole.Member);
        var pending = await CreatePrincipalAsync(tenant.Id, $"pending-{suffix}@grants.test", PrincipalType.AiAgent, MembershipRole.Member);
        var stranger = await CreatePrincipalAsync(tenant.Id, $"stranger-{suffix}@grants.test", PrincipalType.AiAgent, MembershipRole.Member);

        await GrantAsync(tenant.Id, project.Id, planner.Id, owner.Id, approve: true,
            AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge);
        await GrantAsync(tenant.Id, project.Id, executor.Id, owner.Id, approve: true, AgentCapability.ExecuteWorkflow);
        await GrantAsync(tenant.Id, project.Id, pending.Id, owner.Id, approve: false, AgentCapability.ExecuteWorkflow);

        return new World(tenant.Id, owner.Id, project.Id, other.Id, planner.Id, executor.Id, pending.Id, stranger.Id);
    }

    private async Task GrantAsync(
        Guid tenantId, Guid projectId, Guid agentId, Guid ownerId, bool approve, params AgentCapability[] capabilities)
    {
        var owner = _factory.CreateAuthenticatedHumanClient(tenantId, ownerId);
        using var member = await owner.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/members",
            new GrantProjectMembershipRequest(agentId, ProjectRole.Member), Json);
        member.EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var tenant = new TenantId(tenantId);
        var agent = new PrincipalId(agentId);
        foreach (var capability in capabilities)
        {
            var grant = AgentGrant.Propose(tenant, new ProjectId(projectId), agent, capability, null, Classification.Internal);
            if (approve)
                grant.Approve(new PrincipalId(ownerId));
            db.Add(grant);
        }

        if (!await db.AgentCredentials.AnyAsync(c => c.TenantId == tenant && c.AgentId == agent))
            db.Add(AgentCredential.Issue(tenant, agent, "test", "hash", null));
        await db.SaveChangesAsync();
    }

    private async Task<TenantResponse> CreateTenantAsync(string name)
    {
        using var response = await _anon.PostAsJsonAsync("/tenants", new CreateTenantRequest(name), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TenantResponse>(Json))!;
    }

    private async Task<PrincipalResponse> CreatePrincipalAsync(
        Guid tenantId, string email, PrincipalType type, MembershipRole role)
    {
        using var principalResponse = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals", new CreatePrincipalRequest(email, type), Json);
        principalResponse.EnsureSuccessStatusCode();
        var principal = (await principalResponse.Content.ReadFromJsonAsync<PrincipalResponse>(Json))!;

        using var invite = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/members", new InviteMemberRequest(principal.Id, role), Json);
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<MembershipResponse>(Json))!;
        using var activate = await _anon.PostAsync($"/tenants/{tenantId}/members/{membership.Id}/activate", null);
        activate.EnsureSuccessStatusCode();
        return principal;
    }

    private async Task<LifecycleProfileResponse> CreateLifecycleProfileAsync(Guid tenantId)
    {
        using var response = await _anon.PostAsJsonAsync(
            $"/tenants/{tenantId}/lifecycle-profiles",
            new CreateLifecycleProfileRequest("grants", "Grants", "1.0"), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LifecycleProfileResponse>(Json))!;
    }

    private async Task<ProjectResponse> CreateProjectAsync(Guid tenantId, string key, Guid lifecycleProfileId, Guid createdBy)
    {
        var client = _factory.CreateAuthenticatedHumanClient(tenantId, createdBy);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects",
            new CreateProjectRequest(key, key, null, lifecycleProfileId, createdBy), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectResponse>(Json))!;
    }
}
