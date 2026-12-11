using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Contracts.Agents.V1;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// The rules of docs/control-plane-rules.md, each tested against a server that runs as it does in production: with the
/// database rights of the app, and with the workspace membership check on. A test is named after the rule it holds.
/// </summary>
public sealed class ControlPlaneRuleTests : IClassFixture<IdentityTestFactory>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private const string Commit = "3333333333333333333333333333333333333333";

    private readonly IdentityTestFactory _factory;
    private readonly WebApplicationFactory<Program> _server;

    public ControlPlaneRuleTests(IdentityTestFactory factory)
    {
        _factory = factory;
        factory.PrepareDatabase();
        var limited = new NpgsqlConnectionStringBuilder(factory.ConnectionString) { Options = "-c role=devweave_app" }.ConnectionString;
        _server = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DevWeave"] = limited,
                ["Authorization:RequireTenantMembership"] = "true",
            })));
    }

    public void Dispose() => _server.Dispose();

    [Fact]
    public async Task Rule04_Nothing_starts_on_a_plan_version_that_a_newer_one_replaced()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        var first = await LockAsync(seed, 1, Guid.NewGuid());
        var running = await StartAsync(owner, seed, first);

        // Stopped and started again by hand: the plan is still the current one.
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(owner, seed, running, "Suspended")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(owner, seed, running, "Active")).StatusCode);

        var second = await LockAsync(seed, 2, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(owner, seed, running, "Suspended")).StatusCode);

        using var restarted = await MoveAsync(owner, seed, running, "Active");
        Assert.Equal(HttpStatusCode.Conflict, restarted.StatusCode);
        Assert.Contains("version 1 was replaced by version 2", await restarted.Content.ReadAsStringAsync());
        using var created = await CreateCampaignAsync(owner, seed, first);
        Assert.Equal(HttpStatusCode.Conflict, created.StatusCode);
        Assert.Equal(CampaignStatus.Suspended, await StatusAsync(running));

        await StartAsync(owner, seed, second);
    }

    [Fact]
    public async Task Rule04_A_newer_version_that_says_the_same_does_not_stop_work()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        var revision = Guid.NewGuid();
        var running = await StartAsync(owner, seed, await LockAsync(seed, 1, revision));
        await LockAsync(seed, 2, revision);

        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(owner, seed, running, "Suspended")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(owner, seed, running, "Active")).StatusCode);
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("disable")]
    public async Task Rule06_Taking_away_a_key_works_from_the_agents_next_request(string action)
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        var (leaked, leakedClient) = await SignInAsync(owner, seed);
        var (_, otherClient) = await SignInAsync(owner, seed);
        using var first = leakedClient;
        using var second = otherClient;
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);

        using (var taken = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/agents/{seed.Agent.Id.Value}/credentials/{leaked}/{action}", new { actor = seed.Owner.Id.Value }))
            Assert.Equal(HttpStatusCode.OK, taken.StatusCode);

        using var overRest = await first.GetAsync($"{seed.Coordination}/campaigns");
        using var overMcp = await first.PostAsJsonAsync($"{seed.Route}/mcp/rpc", new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name = "get_plan_status", arguments = new { } }));
        foreach (var refused in new[] { overRest, overMcp })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Contains(AgentKeyMiddleware.KeyNoLongerWorks, await refused.Content.ReadAsStringAsync());
        }

        // The agent's other key was not taken away.
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);

        if (action != "disable")
            return;
        using (var back = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/agents/{seed.Agent.Id.Value}/credentials/{leaked}/enable", new { actor = seed.Owner.Id.Value }))
            Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);
    }

    [Fact]
    public async Task Rule06_A_token_that_names_no_key_of_the_agent_is_refused()
    {
        var seed = await SeedAsync();
        _ = IdentityTestFactory.IssueAgentToken(_server.Services, seed.Tenant.Id.Value, seed.Agent.Id.Value);
        var tokens = _server.Services.GetRequiredService<IAccessTokenService>();
        AgentCredentialId otherKey = null!;
        await InDatabaseAsync(async db => otherKey = (await db.AgentCredentials.FirstAsync(key => key.AgentId == seed.OtherAgent.Id)).Id);

        foreach (var key in new[] { null, AgentCredentialId.New(), otherKey })
        {
            using var client = _server.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                tokens.Issue(seed.Tenant.Id, seed.Agent.Id, PrincipalType.AiAgent, TimeSpan.FromMinutes(5), key));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);
        }
    }

    [Fact]
    public async Task Rule07_Only_the_holder_of_the_lease_records_commits_and_asks_for_integration()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var holder = Agent(seed, seed.Agent);
        using var other = Agent(seed, seed.OtherAgent);
        var work = await ReadyWorkAsync(owner, seed);

        using (var early = await RecordAsync(holder, seed, work))
            Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        var lease = await LeaseAsync(holder, seed, work);
        using (var notTheirs = await RecordAsync(other, seed, work))
            Assert.Equal(HttpStatusCode.Conflict, notTheirs.StatusCode);
        var changeSet = await IdAsync(await RecordAsync(holder, seed, work));

        using (var release = await holder.PostAsJsonAsync($"{seed.Coordination}/leases/{lease.Id}/release", new { expectedFence = lease.Fence }, Json))
            Assert.True(release.IsSuccessStatusCode, await release.Content.ReadAsStringAsync());
        using (var late = await RecordAsync(holder, seed, work))
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);

        using (var notTheirs = await QueueAsync(other, seed, changeSet))
            Assert.Equal(HttpStatusCode.Forbidden, notTheirs.StatusCode);
        using (var asked = await QueueAsync(holder, seed, changeSet))
            Assert.Equal(HttpStatusCode.Created, asked.StatusCode);
    }

    [Fact]
    public async Task Rule07_A_commit_belongs_to_a_repository_the_campaign_builds_in()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var holder = Agent(seed, seed.Agent);
        var work = await ReadyWorkAsync(owner, seed);
        await LeaseAsync(holder, seed, work);

        using (var unknown = await RecordAsync(holder, seed, work with { Repository = Guid.NewGuid() }))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using (var elsewhere = await RecordAsync(holder, seed, work with { Repository = await PointerAsync(owner, seed, "acme/other", Commit) }))
            Assert.Equal(HttpStatusCode.Conflict, elsewhere.StatusCode);
        // The same repository at a later commit is still the repository of the campaign.
        using (var later = await RecordAsync(holder, seed, work with { Repository = await PointerAsync(owner, seed, "acme/shop", Commit) }))
            Assert.Equal(HttpStatusCode.Created, later.StatusCode);
    }

    [Theory]
    [InlineData("latest", "github:pr/1", "src/Cart.cs", HttpStatusCode.BadRequest)]
    [InlineData("abc12", "github:pr/1", "src/Cart.cs", HttpStatusCode.BadRequest)]
    [InlineData(Commit, " ", "src/Cart.cs", HttpStatusCode.BadRequest)]
    [InlineData(Commit, "github:pr/1", "src/Cart.cs\nusing System;", HttpStatusCode.BadRequest)]
    [InlineData(Commit, "public static void Main() { private static int x; } import React", "src/Cart.cs", HttpStatusCode.UnprocessableEntity)]
    [InlineData(Commit, "github:pr/1", "ghp_0123456789abcdefghijABCDEFGHIJ", HttpStatusCode.UnprocessableEntity)]
    [InlineData(" 3333333 ", "github:pr/1", "src/Cart.cs", HttpStatusCode.Created)]
    public async Task Rule13_A_change_set_is_a_reference_and_never_carries_code_or_secrets(string commit, string reference, string path, HttpStatusCode expected)
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var holder = Agent(seed, seed.Agent);
        var work = await ReadyWorkAsync(owner, seed);
        await LeaseAsync(holder, seed, work);

        using var response = await holder.PostAsJsonAsync($"{seed.Coordination}/change-sets", new ChangeSetDraft(work.Package, work.Repository, reference, commit, [path]), Json);

        Assert.Equal(expected, response.StatusCode);
        await InDatabaseAsync(async db =>
        {
            var kept = await db.ChangeSets.Where(changeSet => changeSet.ProjectId == seed.Project.Id).ToListAsync();
            Assert.Equal(expected == HttpStatusCode.Created ? ["3333333"] : [], kept.Select(changeSet => changeSet.CommitSha));
        });
    }

    [Fact]
    public async Task Rule15_A_campaign_is_started_and_stopped_only_through_its_own_project()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var neighbour = Person(seed, seed.Neighbour);
        var running = await StartAsync(owner, seed, await LockAsync(seed, 1, Guid.NewGuid()));

        foreach (var state in new[] { "Suspended", "Active" })
        {
            using var reached = await neighbour.PostAsJsonAsync($"{seed.OtherCoordination}/campaigns/{running}/transition", new TransitionCommand(state, "test", 1, Guid.NewGuid().ToString("N")), Json);
            Assert.Equal(HttpStatusCode.NotFound, reached.StatusCode);
        }
        Assert.Equal(CampaignStatus.Active, await StatusAsync(running));
    }

    private sealed record Work(Guid Package, Guid Repository);

    private async Task<Work> ReadyWorkAsync(HttpClient owner, Seed seed)
    {
        var baseline = await LockAsync(seed, 1, Guid.NewGuid());
        var campaign = await StartAsync(owner, seed, baseline);
        var package = await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/packages", new PackageDraft(campaign, baseline, "Build the cart", [], [], []), Json));
        return new Work(package, await PointerAsync(owner, seed));
    }

    private async Task<LeaseView> LeaseAsync(HttpClient agent, Seed seed, Work work)
    {
        var runtime = await IdAsync(await agent.PostAsJsonAsync($"{seed.Coordination}/runtimes", new RuntimeRegistration(Guid.Empty, "laptop", "1.0", ["code.write"], $"attest-{Guid.NewGuid():N}"), Json));
        agent.DefaultRequestHeaders.Add("X-Runtime-Id", runtime.ToString());
        using var response = await agent.PostAsJsonAsync($"{seed.Coordination}/leases", new LeaseRequest(work.Package, runtime, "src/shop", DateTimeOffset.UtcNow.AddMinutes(20), 0, Guid.NewGuid().ToString("N")), Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LeaseView>(Json))!;
    }

    private static Task<HttpResponseMessage> RecordAsync(HttpClient client, Seed seed, Work work) =>
        client.PostAsJsonAsync($"{seed.Coordination}/change-sets", new ChangeSetDraft(work.Package, work.Repository, "github:pr/1", Commit, ["src/Cart.cs"]), Json);

    private static Task<HttpResponseMessage> QueueAsync(HttpClient client, Seed seed, Guid changeSet) =>
        client.PostAsJsonAsync($"{seed.Coordination}/integration-queue", new { changeSetId = changeSet, idempotencyKey = Guid.NewGuid().ToString("N") }, Json);

    private static async Task<Guid> StartAsync(HttpClient owner, Seed seed, Guid baseline)
    {
        var campaign = await IdAsync(await CreateCampaignAsync(owner, seed, baseline));
        using var started = await MoveAsync(owner, seed, campaign, "Active");
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        return campaign;
    }

    private static async Task<HttpResponseMessage> CreateCampaignAsync(HttpClient owner, Seed seed, Guid baseline) =>
        await owner.PostAsJsonAsync($"{seed.Coordination}/campaigns", new CampaignDraft(baseline, [await PointerAsync(owner, seed)], "Build the shop", "Mediated", Guid.NewGuid().ToString("N")), Json);

    private static Task<HttpResponseMessage> MoveAsync(HttpClient client, Seed seed, Guid campaign, string state) =>
        client.PostAsJsonAsync($"{seed.Coordination}/campaigns/{campaign}/transition", new TransitionCommand(state, "test", 1, Guid.NewGuid().ToString("N")), Json);

    private static async Task<Guid> PointerAsync(HttpClient owner, Seed seed, string repository = "acme/shop", string commit = "1111111111111111111111111111111111111111") =>
        await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/codebase-targets", new CodebaseTargetDraft("github", repository, "main", commit), Json));

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
    }

    private async Task<(Guid Key, HttpClient Client)> SignInAsync(HttpClient owner, Seed seed)
    {
        using var issued = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/agents/{seed.Agent.Id.Value}/credentials", new IssueAgentCredentialRequest("laptop", null), Json);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var body = await issued.Content.ReadFromJsonAsync<AgentCredentialIssuedResponse>(Json);
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Anonymous", "true");
        using var signedIn = await client.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/agent-credentials/{body!.Id}/authenticate", new ExchangeCredentialRequest(body.PlainTextSecret), Json);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-Anonymous");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await signedIn.Content.ReadFromJsonAsync<AccessTokenResponse>(Json))!.AccessToken);
        return (body.Id, client);
    }

    private HttpClient Person(Seed seed, Principal person)
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IdentityTestFactory.IssueTestOidcToken(seed.Tenant.Id.Value, person.Id.Value));
        return client;
    }

    private HttpClient Agent(Seed seed, Principal agent)
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IdentityTestFactory.IssueAgentToken(_server.Services, seed.Tenant.Id.Value, agent.Id.Value));
        return client;
    }

    private async Task<Guid> LockAsync(Seed seed, int version, Guid revision)
    {
        var baseline = PlanBaseline.Lock(seed.Tenant.Id, seed.Project.Id, $"Version {version}", [revision], [], ["It works"], version);
        await InDatabaseAsync(async db =>
        {
            db.Add(baseline);
            await db.SaveChangesAsync();
        });
        return baseline.Id.Value;
    }

    private async Task<CampaignStatus> StatusAsync(Guid campaign)
    {
        var status = CampaignStatus.Failed;
        await InDatabaseAsync(async db => status = (await db.ExecutionCampaigns.SingleAsync(entry => entry.Id == new CampaignId(campaign))).Status);
        return status;
    }

    private async Task InDatabaseAsync(Func<DevWeaveDbContext, Task> look)
    {
        using var scope = _factory.Services.CreateScope();
        await look(scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>());
    }

    private async Task<Seed> SeedAsync()
    {
        var tenant = Tenant.Create($"Rules {Guid.NewGuid():N}");
        Principal Create(string name, PrincipalType type) => Principal.Create(tenant.Id, $"{name}-{Guid.NewGuid():N}@example.test", type);
        Membership InWorkspace(Principal person, MembershipRole role)
        {
            var membership = Membership.Invite(tenant.Id, person.Id, role);
            membership.Activate();
            return membership;
        }
        var owner = Create("owner", PrincipalType.Human);
        var neighbour = Create("neighbour", PrincipalType.Human);
        var agent = Create("agent", PrincipalType.AiAgent);
        var otherAgent = Create("other-agent", PrincipalType.AiAgent);
        var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
        var project = Project.Create(tenant.Id, "Shop", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        var other = Project.Create(tenant.Id, "Bakery", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        AgentGrant Allow(Principal who)
        {
            var grant = AgentGrant.Propose(tenant.Id, project.Id, who.Id, AgentCapability.ExecuteWorkflow, null, Classification.Internal);
            grant.Approve(owner.Id);
            return grant;
        }
        await InDatabaseAsync(async db =>
        {
            db.AddRange(tenant, owner, neighbour, agent, otherAgent, profile, project, other,
                InWorkspace(owner, MembershipRole.Owner), InWorkspace(neighbour, MembershipRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, owner.Id, ProjectRole.Owner),
                ProjectMembership.Grant(tenant.Id, other.Id, neighbour.Id, ProjectRole.Owner),
                ProjectMembership.Grant(tenant.Id, project.Id, agent.Id, ProjectRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, otherAgent.Id, ProjectRole.Member),
                AgentCredential.Issue(tenant.Id, otherAgent.Id, "test", "hashed-test-secret", null),
                Allow(agent), Allow(otherAgent));
            await db.SaveChangesAsync();
        });
        return new Seed(tenant, project, other, owner, neighbour, agent, otherAgent);
    }

    private sealed record Seed(Tenant Tenant, Project Project, Project Other, Principal Owner, Principal Neighbour, Principal Agent, Principal OtherAgent)
    {
        public string Route => $"/tenants/{Tenant.Id.Value}/projects/{Project.Id.Value}";
        public string Coordination => $"{Route}/coordination";
        public string OtherCoordination => $"/tenants/{Tenant.Id.Value}/projects/{Other.Id.Value}/coordination";
    }
}
