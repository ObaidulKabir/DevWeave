using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Planning;
using DevWeave.Application.Projects;
using DevWeave.Contracts.Agents.V1;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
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
        Assert.Contains("version 1.0 was replaced by version 2.0", await restarted.Content.ReadAsStringAsync());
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

    [Fact]
    public async Task Rule05_People_see_which_waiting_work_the_locked_plan_does_not_hold()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var member = Person(seed, seed.Member);
        using var agent = Agent(seed, seed.Agent);
        var requirement = KnowledgeItemId.New();
        var (locked, newer) = (KnowledgeRevisionId.New(), KnowledgeRevisionId.New());
        WorkItem Item(string key) => WorkItem.Create(seed.Tenant.Id, seed.Project.Id, key, $"Build {key}", "Done when it works.", null, null, null, WorkPriority.Normal, seed.Owner.Id);
        var (inPlan, unnamed, ahead, half, cancelled) = (Item("W-1"), Item("W-2"), Item("W-3"), Item("W-4"), Item("W-5"));
        cancelled.ChangePlannedState(PlannedWorkState.Cancelled, seed.Owner.Id, "Not needed.", cancelled.Version);
        PlanWorkLink Builds(WorkItem item, KnowledgeItemId what, KnowledgeRevisionId revision) => PlanWorkLink.Create(seed.Tenant.Id, seed.Project.Id, item.Id, what, revision, seed.Owner.Id);
        await InDatabaseAsync(async db =>
        {
            // Only the comparison is tested here, so the requirements themselves are left out.
            await db.Database.OpenConnectionAsync();
            await db.Database.ExecuteSqlRawAsync("SET session_replication_role = replica");
            db.AddRange(inPlan, unnamed, ahead, half, cancelled,
                Builds(inPlan, requirement, locked), Builds(ahead, requirement, newer),
                Builds(half, requirement, locked), Builds(half, KnowledgeItemId.New(), newer));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("SET session_replication_role = origin");
        });
        async Task<ProjectPlanCoverage[]> ReadAsync(HttpClient reader) =>
            (await reader.GetFromJsonAsync<ProjectPlanCoverage[]>($"/tenants/{seed.Tenant.Id.Value}/plan-coverage", Json))!;

        var before = (await ReadAsync(owner)).Single(row => row.ProjectId == seed.Project.Id.Value);
        Assert.Equal((0, 4), (before.PlanVersion, before.Waiting));
        Assert.All(before.Outside, work => Assert.Equal("NoLockedPlan", work.Reason));
        Assert.Equal(4, before.Outside.Count);

        await LockAsync(seed, 1, locked.Value);
        var after = (await ReadAsync(owner)).Single(row => row.ProjectId == seed.Project.Id.Value);
        Assert.Equal((1, 4), (after.PlanVersion, after.Waiting));
        Assert.Equal([("W-2", "NamesNoRequirement"), ("W-3", "NotInLockedPlan"), ("W-4", "NotInLockedPlan")], after.Outside.Select(work => (work.Key, work.Reason)));

        // The plan that counts is the newest one.
        await LockAsync(seed, 2, newer.Value);
        Assert.Equal(["W-1", "W-2", "W-4"], (await ReadAsync(owner)).Single(row => row.ProjectId == seed.Project.Id.Value).Outside.Select(work => work.Key));

        // Everybody reads about the projects they have access to, and an agent does not read it at all.
        Assert.Equal(2, (await ReadAsync(owner)).Length);
        Assert.Equal(seed.Project.Id.Value, Assert.Single(await ReadAsync(member)).ProjectId);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"/tenants/{seed.Tenant.Id.Value}/plan-coverage")).StatusCode);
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
    public async Task Rule07_Two_agents_never_hold_overlapping_parts_of_the_same_repository()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var one = Agent(seed, seed.Agent);
        using var other = Agent(seed, seed.OtherAgent);
        var baseline = await LockAsync(seed, 1, Guid.NewGuid());
        async Task<Guid> WorkAsync(string repository)
        {
            var campaign = await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/campaigns", new CampaignDraft(baseline, [await PointerAsync(owner, seed, repository)], $"Build {repository}", "Mediated", Guid.NewGuid().ToString("N")), Json));
            Assert.Equal(HttpStatusCode.OK, (await MoveAsync(owner, seed, campaign, "Active")).StatusCode);
            return await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/packages", new PackageDraft(campaign, baseline, "Build the cart", [], [], []), Json));
        }
        var (shop, sameShop, admin) = (await WorkAsync("acme/shop"), await WorkAsync("acme/shop"), await WorkAsync("acme/admin"));
        var (mine, theirs) = (await RuntimeAsync(one, seed), await RuntimeAsync(other, seed));

        Assert.Equal(HttpStatusCode.Created, (await TakeAsync(one, seed, shop, mine, "src/Shop, docs")).StatusCode);
        // Inside it, around it, with a wildcard, and from another campaign in the same repository.
        foreach (var (work, scope) in new[] { (shop, "src/Shop/Cart.cs"), (shop, "src"), (shop, "**/*.cs"), (sameShop, "paths:/docs/guide.md") })
        {
            using var refused = await TakeAsync(other, seed, work, theirs, scope);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("Another agent holds src/Shop, docs until", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.Created, (await TakeAsync(other, seed, sameShop, theirs, "src/Pay")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await TakeAsync(other, seed, admin, theirs, "src/Shop")).StatusCode);
        // What an agent holds itself is no obstacle for it.
        Assert.Equal(HttpStatusCode.Created, (await TakeAsync(one, seed, shop, mine, "src/Shop/Cart.cs")).StatusCode);

        foreach (var scope in new[] { "the order page", "src/Pay/../Shop", " " })
            Assert.Equal(HttpStatusCode.BadRequest, (await TakeAsync(other, seed, shop, theirs, scope)).StatusCode);
    }

    [Fact]
    public async Task Rule07_Work_of_a_stopped_campaign_keeps_nobody_out()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var one = Agent(seed, seed.Agent);
        using var other = Agent(seed, seed.OtherAgent);
        var work = await ReadyWorkAsync(owner, seed);
        await LeaseAsync(one, seed, work);
        var runtime = await RuntimeAsync(other, seed);
        var campaign = Guid.Empty;
        await InDatabaseAsync(async db => campaign = (await db.WorkPackages.SingleAsync(package => package.Id == new WorkPackageId(work.Package))).CampaignId.Value);
        await MoveAsync(owner, seed, campaign, "Suspended");

        var next = await LockAsync(seed, 2, Guid.NewGuid());
        var package = await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/packages", new PackageDraft(await StartAsync(owner, seed, next), next, "Build the cart again", [], [], []), Json));
        Assert.Equal(HttpStatusCode.Created, (await TakeAsync(other, seed, package, runtime, "src/shop")).StatusCode);
    }

    [Fact]
    public async Task Rule07_When_two_agents_ask_at_the_same_moment_one_gets_the_part()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var one = Agent(seed, seed.Agent);
        using var other = Agent(seed, seed.OtherAgent);
        var work = await ReadyWorkAsync(owner, seed);
        var (mine, theirs) = (await RuntimeAsync(one, seed), await RuntimeAsync(other, seed));

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(turn => turn % 2 == 0
            ? TakeAsync(one, seed, work.Package, mine, $"src/Shop/Part{turn}")
            : TakeAsync(other, seed, work.Package, theirs, "src/Shop")));

        var holders = answers.Select((answer, turn) => (answer.StatusCode, Agent: turn % 2)).Where(answer => answer.StatusCode == HttpStatusCode.Created).Select(answer => answer.Agent).Distinct();
        Assert.Single(holders);
        Assert.All(answers, answer => Assert.Contains(answer.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
    }

    [Fact]
    public async Task Rule07_Nobody_holds_work_longer_than_the_limit_or_renews_what_ran_out()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var holder = Agent(seed, seed.Agent);
        var work = await ReadyWorkAsync(owner, seed);
        var runtime = await RuntimeAsync(holder, seed);

        Assert.Equal(HttpStatusCode.BadRequest, (await TakeAsync(holder, seed, work.Package, runtime, "src", DateTimeOffset.UtcNow.AddMinutes(-1))).StatusCode);
        using var taken = await TakeAsync(holder, seed, work.Package, runtime, "src", DateTimeOffset.UtcNow.AddYears(10));
        var lease = (await taken.Content.ReadFromJsonAsync<LeaseView>(Json))!;
        Assert.InRange(lease.ExpiresAt, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow + TaskLease.MaxHold);

        Task<HttpResponseMessage> RenewAsync(DateTimeOffset until) => holder.PostAsJsonAsync($"{seed.Coordination}/leases/{lease.Id}/renew", new { expectedFence = lease.Fence, expiresAt = until }, Json);
        using (var renewed = await RenewAsync(DateTimeOffset.UtcNow.AddYears(10)))
            Assert.InRange((await renewed.Content.ReadFromJsonAsync<LeaseView>(Json))!.ExpiresAt, lease.ExpiresAt, DateTimeOffset.UtcNow + TaskLease.MaxHold);

        await InDatabaseAsync(async db =>
        {
            var row = await db.TaskLeases.SingleAsync(entry => entry.Id == new LeaseId(lease.Id));
            db.Entry(row).Property(nameof(TaskLease.ExpiresAt)).CurrentValue = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.Conflict, (await RenewAsync(DateTimeOffset.UtcNow.AddMinutes(10))).StatusCode);
    }

    [Fact]
    public async Task Rule03_An_agent_does_not_cancel_planned_work_bring_it_back_or_take_it_off_the_list()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var planner = Agent(seed, seed.Agent);
        var item = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, "W-1", "Build the cart", "Done when a cake is in it.", null, null, null, WorkPriority.Normal, seed.Owner.Id);
        await InDatabaseAsync(async db =>
        {
            var grants = new[] { AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge }.Select(capability => AgentGrant.Propose(seed.Tenant.Id, seed.Project.Id, seed.Agent.Id, capability, null, Classification.Internal)).ToList();
            grants.ForEach(grant => grant.Approve(seed.Owner.Id));
            db.Add(item);
            db.AddRange(grants);
            await db.SaveChangesAsync();
        });
        async Task<string> ToAsync(string state) => await (await planner.PostAsJsonAsync($"{seed.Route}/mcp/rpc",
            new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name = "update_work_item_plan_state", arguments = new { key = "W-1", state, reason = "I think so." } }))).Content.ReadAsStringAsync();
        async Task<PlannedWorkState> NowAsync()
        {
            var state = PlannedWorkState.Planned;
            await InDatabaseAsync(async db => state = (await db.WorkItems.SingleAsync(row => row.Id == item.Id)).PlannedState);
            return state;
        }

        Assert.Contains("-32003", await ToAsync("Cancelled"));
        Assert.Equal(PlannedWorkState.Planned, await NowAsync());
        Assert.DoesNotContain("\"error\"", await ToAsync("Ready"));
        Assert.Contains("-32003", await ToAsync("InProgress"));
        Assert.Equal(PlannedWorkState.Ready, await NowAsync());

        using (var cancelled = await owner.PatchAsJsonAsync($"{seed.Route}/work-items/{item.Id.Value}/planned-state", new { state = "Cancelled", reason = "We sell no carts.", expectedVersion = 2 }, Json))
            Assert.True(cancelled.IsSuccessStatusCode, await cancelled.Content.ReadAsStringAsync());
        Assert.Contains("-32003", await ToAsync("Planned"));
        Assert.Equal(PlannedWorkState.Cancelled, await NowAsync());
    }

    [Fact]
    public async Task Rule06_An_offer_is_answered_by_the_agent_it_was_made_to()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var invited = Agent(seed, seed.Agent);
        using var other = Agent(seed, seed.OtherAgent);
        using var neighbour = Person(seed, seed.Neighbour);
        var campaign = await StartAsync(owner, seed, await LockAsync(seed, 1, Guid.NewGuid()));
        var runtime = await RuntimeAsync(invited, seed);
        var offer = await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/offers", new OfferDraft(campaign, runtime, ["code.write"], DateTimeOffset.UtcNow.AddHours(1)), Json));
        Task<HttpResponseMessage> AnswerAsync(HttpClient client, string coordination) => client.PostAsJsonAsync($"{coordination}/offers/{offer}/decide", new { accept = true }, Json);

        Assert.Equal(HttpStatusCode.Forbidden, (await AnswerAsync(other, seed.Coordination)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AnswerAsync(neighbour, seed.OtherCoordination)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AnswerAsync(invited, seed.Coordination)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AnswerAsync(invited, seed.Coordination)).StatusCode);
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
    public async Task Rule03_Only_an_Owner_or_Admin_starts_and_stops_campaigns_stops_agents_and_decides_integrations()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var member = Person(seed, seed.Member);
        var baseline = await LockAsync(seed, 1, Guid.NewGuid());
        var running = await StartAsync(owner, seed, baseline);
        var request = Guid.NewGuid();

        foreach (var refused in new[]
                 {
                     await CreateCampaignAsync(member, seed, baseline),
                     await MoveAsync(member, seed, running, "Suspended"),
                     await StopAsync(member, seed, "It loops."),
                     await member.PostAsync($"{seed.Coordination}/stops/{request}/lift", null),
                     await member.PostAsJsonAsync($"{seed.Coordination}/integration-queue/{request}/decide", new { expectedFence = 0 }),
                     await member.PostAsJsonAsync($"{seed.Coordination}/integration-queue/{request}/stage", new { stage = "Reviewed", note = "Read it." }),
                 })
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);

        Assert.Equal(CampaignStatus.Active, await StatusAsync(running));
        Assert.Equal("[]", await member.GetStringAsync($"{seed.Coordination}/stops"));
    }

    [Fact]
    public async Task Rule11_A_stopped_agent_is_refused_on_every_route_and_what_it_held_is_free_for_others()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var agent = Agent(seed, seed.Agent);
        using var other = Agent(seed, seed.OtherAgent);
        var work = await ReadyWorkAsync(owner, seed);
        await LeaseAsync(agent, seed, work);
        var item = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, "W-1", "Build the cart", "Done when a cake is in it.", null, null, null, WorkPriority.Normal, seed.Owner.Id);
        var started = item.Report(ReportedExecutionState.InProgress, seed.Agent.Id, "On it.", item.Version);
        await InDatabaseAsync(async db =>
        {
            db.Add(item);
            db.AddRange(started);
            await db.SaveChangesAsync();
        });

        foreach (var reason in new[] { " ", "password=hunter2", new string('x', 501) })
            Assert.Equal(HttpStatusCode.BadRequest, (await StopAsync(owner, seed, reason)).StatusCode);
        using var stopped = await StopAsync(owner, seed, "It loops.");
        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        var stop = (await stopped.Content.ReadFromJsonAsync<AgentStopView>(Json))!;
        Assert.Equal((seed.Agent.Id.Value, "It loops.", seed.Owner.Id.Value), (stop.AgentId, stop.Reason, stop.StoppedBy));
        // Stopping it twice is still one stop.
        Assert.Equal(stop.Id, (await (await StopAsync(owner, seed, "Again.")).Content.ReadFromJsonAsync<AgentStopView>(Json))!.Id);

        using (var overRest = await RecordAsync(agent, seed, work))
            Assert.Equal(HttpStatusCode.Forbidden, overRest.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);
        Assert.Contains("stopped this agent", await (await ToolAsync(agent, seed, "get_plan_status")).Content.ReadAsStringAsync());

        // Another agent takes the same part at once, and the work it had started is on the list again.
        await LeaseAsync(other, seed, work);
        await InDatabaseAsync(async db => Assert.Equal(ReportedExecutionState.NotStarted, (await db.WorkItems.SingleAsync(row => row.Id == item.Id)).ReportedState));

        using (var lifted = await owner.PostAsync($"{seed.Coordination}/stops/{stop.Id}/lift", null))
            Assert.Equal(HttpStatusCode.NoContent, lifted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);
        Assert.DoesNotContain("stopped this agent", await (await ToolAsync(agent, seed, "get_plan_status")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Rule15_An_agent_stopped_in_one_project_goes_on_in_another()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var neighbour = Person(seed, seed.Neighbour);
        using var agent = Agent(seed, seed.Agent);
        await InDatabaseAsync(async db =>
        {
            var grant = AgentGrant.Propose(seed.Tenant.Id, seed.Other.Id, seed.Agent.Id, AgentCapability.ExecuteWorkflow, null, Classification.Internal);
            grant.Approve(seed.Owner.Id);
            db.Add(grant);
            await db.SaveChangesAsync();
        });

        var stop = (await (await StopAsync(owner, seed, "It loops.")).Content.ReadFromJsonAsync<AgentStopView>(Json))!;

        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"{seed.Coordination}/campaigns")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"{seed.OtherCoordination}/campaigns")).StatusCode);
        Assert.Equal("[]", await neighbour.GetStringAsync($"{seed.OtherCoordination}/stops"));
        Assert.Equal(HttpStatusCode.NotFound, (await neighbour.PostAsync($"{seed.OtherCoordination}/stops/{stop.Id}/lift", null)).StatusCode);
    }

    [Fact]
    public async Task Rule14_The_history_of_a_project_says_who_did_what_and_why()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var member = Person(seed, seed.Member);
        using var neighbour = Person(seed, seed.Neighbour);
        using var holder = Agent(seed, seed.Agent);
        var work = await ReadyWorkAsync(owner, seed);
        var lease = await LeaseAsync(holder, seed, work);
        var changeSet = await IdAsync(await RecordAsync(holder, seed, work));
        await QueueAsync(holder, seed, changeSet);
        await holder.PostAsJsonAsync($"{seed.Coordination}/leases/{lease.Id}/release", new { expectedFence = lease.Fence }, Json);
        await StopAsync(owner, seed, "Enough for today.");

        var history = (await member.GetFromJsonAsync<ProjectHistoryEntry[]>($"{seed.Route}/history", Json))!;

        Assert.Equal(
            ["agent.stopped", "lease.released", "integration.requested", "change_set.recorded", "lease.taken", "agent.connected", "work.package.created", "campaign.started", "campaign.created"],
            history.Select(entry => entry.Action).Where(action => !action.StartsWith("project.", StringComparison.Ordinal) && !action.StartsWith("source_control.", StringComparison.Ordinal)));
        Assert.Equal([false, true, true, true, true, true, false, false, false], history.Select(entry => entry.ByAgent));
        var stopped = history[0];
        Assert.Equal((seed.Owner.Id.Value, seed.Owner.Email, seed.Agent.Email, "Enough for today."), (stopped.ActorId, stopped.Actor, stopped.Subject, stopped.Detail));
        Assert.Equal(("Build the cart", "Commit 3333333"), (history.Single(entry => entry.Action == "change_set.recorded").Subject, history.Single(entry => entry.Action == "change_set.recorded").Detail));
        Assert.Equal(2, (await member.GetFromJsonAsync<ProjectHistoryEntry[]>($"{seed.Route}/history?limit=2", Json))!.Length);

        Assert.Equal(HttpStatusCode.NotFound, (await neighbour.GetAsync($"{seed.Route}/history")).StatusCode);
        Assert.Equal("[]", await neighbour.GetStringAsync($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Other.Id.Value}/history"));
    }

    [Fact]
    public async Task Rule14_The_history_leaves_out_items_the_reader_may_not_see()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        using var member = Person(seed, seed.Member);
        var open = await KnowledgeAsync(seed, "K-1", "Sell cakes", Classification.Internal);
        var secret = await KnowledgeAsync(seed, "K-2", "Buy the shop next door", Classification.Restricted);
        foreach (var (item, revision) in new[] { open, secret })
            using (var approved = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/knowledge/{item}/approve", new { revisionId = revision, comment = "Agreed." }, Json))
                Assert.True(approved.IsSuccessStatusCode, await approved.Content.ReadAsStringAsync());

        Assert.Equal(["K-2 Buy the shop next door", "K-1 Sell cakes"], (await owner.GetFromJsonAsync<ProjectHistoryEntry[]>($"{seed.Route}/history", Json))!.Select(entry => entry.Subject));
        Assert.Equal(["K-1 Sell cakes"], (await member.GetFromJsonAsync<ProjectHistoryEntry[]>($"{seed.Route}/history", Json))!.Select(entry => entry.Subject));
    }

    [Fact]
    public async Task Rule14_Keys_and_permissions_keep_who_gave_and_took_them()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.Owner);
        var (key, client) = await SignInAsync(owner, seed);
        client.Dispose();
        var agent = $"/tenants/{seed.Tenant.Id.Value}/agents/{seed.Agent.Id.Value}";
        using (var revoked = await owner.PostAsJsonAsync($"{agent}/credentials/{key}/revoke", new { actor = seed.Owner.Id.Value }))
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        using (var proposed = await owner.PostAsJsonAsync($"/tenants/{seed.Tenant.Id.Value}/agent-grants", new { agentId = seed.Agent.Id.Value, projectId = seed.Project.Id.Value, capability = "ReadKnowledge", classificationCeiling = "Internal" }, Json))
            Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);

        await InDatabaseAsync(async db =>
        {
            var rows = await db.AuditLogs.Where(row => row.TenantId == seed.Tenant.Id).OrderBy(row => row.OccurredAt).ToListAsync();
            Assert.Equal(["agent.key.issued", "agent.key.revoked", "agent.permission.proposed"], rows.Select(row => row.Action));
            Assert.All(rows, row => Assert.Equal(seed.Owner.Id, row.ActorId));
        });
    }

    [Fact]
    public async Task Members_find_their_own_projects_and_see_whether_they_may_manage_them()
    {
        var seed = await SeedAsync();
        async Task<(string Name, bool? MayManage)[]> ProjectsOfAsync(Principal person)
        {
            using var client = Person(seed, person);
            return (await client.GetFromJsonAsync<ProjectResponse[]>($"/tenants/{seed.Tenant.Id.Value}/projects", Json))!.Select(project => (project.Name, project.MayManage)).OrderBy(project => project.Name).ToArray();
        }

        Assert.Equal([("Bakery", true), ("Shop", true)], await ProjectsOfAsync(seed.Owner));
        Assert.Equal([("Shop", false)], await ProjectsOfAsync(seed.Member));
        Assert.Equal([("Bakery", true)], await ProjectsOfAsync(seed.Neighbour));

        using var member = Person(seed, seed.Member);
        Assert.Equal("Member", (await member.GetFromJsonAsync<JsonElement>($"/tenants/{seed.Tenant.Id.Value}/me")).GetProperty("workspaceRole").GetString());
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

    private static Task<HttpResponseMessage> StopAsync(HttpClient client, Seed seed, string reason) =>
        client.PostAsJsonAsync($"{seed.Coordination}/stops", new AgentStopRequest(seed.Agent.Id.Value, reason), Json);

    private static Task<HttpResponseMessage> ToolAsync(HttpClient agent, Seed seed, string name) =>
        agent.PostAsJsonAsync($"{seed.Route}/mcp/rpc", new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name, arguments = new { } }));

    private async Task<(Guid Item, Guid Revision)> KnowledgeAsync(Seed seed, string key, string title, Classification classification)
    {
        var item = KnowledgeItem.Create(seed.Tenant.Id, seed.Project.Id, key, title, classification, RepresentationKind.Text, "doc.note", "1.0", seed.Agent.Id);
        var revision = item.AddRevision("1.0", "{\"summary\":\"Plan\"}", seed.Agent.Id, "First", null, null, 0);
        await InDatabaseAsync(async db =>
        {
            db.AddRange(item, revision);
            await db.SaveChangesAsync();
        });
        return (item.Id.Value, revision.Id.Value);
    }

    private async Task<Work> ReadyWorkAsync(HttpClient owner, Seed seed)
    {
        var baseline = await LockAsync(seed, 1, Guid.NewGuid());
        var campaign = await StartAsync(owner, seed, baseline);
        var package = await IdAsync(await owner.PostAsJsonAsync($"{seed.Coordination}/packages", new PackageDraft(campaign, baseline, "Build the cart", [], [], []), Json));
        return new Work(package, await PointerAsync(owner, seed));
    }

    private static async Task<Guid> RuntimeAsync(HttpClient agent, Seed seed)
    {
        var runtime = await IdAsync(await agent.PostAsJsonAsync($"{seed.Coordination}/runtimes", new RuntimeRegistration(Guid.Empty, "laptop", "1.0", ["code.write"], $"attest-{Guid.NewGuid():N}"), Json));
        agent.DefaultRequestHeaders.Add("X-Runtime-Id", runtime.ToString());
        return runtime;
    }

    private static Task<HttpResponseMessage> TakeAsync(HttpClient agent, Seed seed, Guid package, Guid runtime, string scope, DateTimeOffset? until = null) =>
        agent.PostAsJsonAsync($"{seed.Coordination}/leases", new LeaseRequest(package, runtime, scope, until ?? DateTimeOffset.UtcNow.AddMinutes(20), 0, Guid.NewGuid().ToString("N")), Json);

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
        var member = Create("member", PrincipalType.Human);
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
            db.AddRange(tenant, owner, neighbour, member, agent, otherAgent, profile, project, other,
                InWorkspace(owner, MembershipRole.Owner), InWorkspace(neighbour, MembershipRole.Member), InWorkspace(member, MembershipRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, member.Id, ProjectRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, owner.Id, ProjectRole.Owner),
                ProjectMembership.Grant(tenant.Id, other.Id, neighbour.Id, ProjectRole.Owner),
                ProjectMembership.Grant(tenant.Id, project.Id, agent.Id, ProjectRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, otherAgent.Id, ProjectRole.Member),
                AgentCredential.Issue(tenant.Id, otherAgent.Id, "test", "hashed-test-secret", null),
                Allow(agent), Allow(otherAgent));
            await db.SaveChangesAsync();
        });
        return new Seed(tenant, project, other, owner, neighbour, member, agent, otherAgent);
    }

    private sealed record Seed(Tenant Tenant, Project Project, Project Other, Principal Owner, Principal Neighbour, Principal Member, Principal Agent, Principal OtherAgent)
    {
        public string Route => $"/tenants/{Tenant.Id.Value}/projects/{Project.Id.Value}";
        public string Coordination => $"{Route}/coordination";
        public string OtherCoordination => $"/tenants/{Tenant.Id.Value}/projects/{Other.Id.Value}/coordination";
    }
}
