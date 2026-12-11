using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Contracts.SourceControl.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// What the Source control page reads and changes (source-control phase 1, slice 3). The server runs as it does in production: with
/// the database rights of the app, and with the workspace membership check on.
/// </summary>
public sealed class SourceControlPageIntegrationTests : IClassFixture<IdentityTestFactory>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private const string First = "1111111111111111111111111111111111111111";
    private const string Second = "2222222222222222222222222222222222222222";

    private readonly IdentityTestFactory _factory;
    private readonly WebApplicationFactory<Program> _server;

    public SourceControlPageIntegrationTests(IdentityTestFactory factory)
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
    public async Task A_retired_pointer_starts_no_campaign_and_agents_do_not_see_it_until_it_is_restored()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var agent = Agent(seed);
        var id = await RegisterAsync(owner, seed, First);
        var baseline = PlanBaseline.Lock(seed.Tenant.Id, seed.Project.Id, "Sell cakes", [Guid.NewGuid()], [], [], 1);
        await InDatabaseAsync(async db => { db.Add(baseline); await db.SaveChangesAsync(); });
        Task<HttpResponseMessage> StartAsync() => owner.PostAsJsonAsync($"{seed.Coordination}/campaigns",
            new CampaignDraft(baseline.Id.Value, [id], "Build the shop", "Mediated", Guid.NewGuid().ToString()), Json);

        var retired = await ChangeAsync(owner, seed, id, "retire");
        Assert.Equal(("Retired", false), (retired.State, retired.IsPrimary));
        Assert.NotNull(retired.RetiredAt);

        using (var refused = await StartAsync())
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("is retired", await refused.Content.ReadAsStringAsync());
        }
        Assert.Empty(await PointersAsync(owner, seed));
        Assert.DoesNotContain(First, (await ToolAsync(agent, seed, "list_codebase_targets", new { })).GetProperty("result").GetRawText());
        // The page still shows it, so that somebody can bring it back.
        Assert.Equal(id, Assert.Single(await PointersAsync(owner, seed, withRetired: true)).Id);

        // An agent that registers the same commit again does not undo what the owner decided, and is told why.
        var again = await ToolAsync(agent, seed, "register_codebase_target",
            new { provider = "github", repositoryId = "acme/shop", targetBranch = "main", baseCommitSha = First });
        Assert.Contains("was retired", again.GetProperty("error").GetProperty("message").GetString());

        Assert.Equal("Accepted", (await ChangeAsync(owner, seed, id, "restore")).State);
        using (var started = await StartAsync())
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);

        // Retired once more, the campaign that already runs keeps its pinned commit.
        await ChangeAsync(owner, seed, id, "retire");
        var campaigns = await owner.GetFromJsonAsync<JsonElement>($"{seed.Coordination}/campaigns");
        Assert.Equal(First, Assert.Single(Assert.Single(campaigns.EnumerateArray()).GetProperty("pins").EnumerateArray()).GetProperty("baseCommitSha").GetString());

        await InDatabaseAsync(async db =>
        {
            var actions = await db.AuditLogs.Where(row => row.TenantId == seed.Tenant.Id && row.ResourceType == "CodebaseTarget")
                .OrderBy(row => row.OccurredAt).Select(row => row.Action).ToListAsync();
            Assert.Equal(["project.codebase_target.retired", "project.codebase_target.restored", "project.codebase_target.retired"], actions);
        });
    }

    [Fact]
    public async Task Each_repository_has_one_primary_pointer_and_an_agent_cannot_take_its_place()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var agent = Agent(seed);
        var first = await RegisterAsync(owner, seed, First);
        await ToolAsync(agent, seed, "register_codebase_target",
            new { provider = "github", repositoryId = "Acme/Shop", targetBranch = "main", baseCommitSha = Second });
        var other = await RegisterAsync(owner, seed, First, "acme/admin");

        // The first one of a repository is primary. A newer one waits until somebody chooses it, however its name is written.
        var pointers = await PointersAsync(owner, seed);
        Assert.Equal(new[] { first, other }.Order(), pointers.Where(pointer => pointer.IsPrimary).Select(pointer => pointer.Id).Order());
        var second = pointers.Single(pointer => pointer.BaseCommitSha == Second).Id;

        Assert.True((await ChangeAsync(owner, seed, second, "primary")).IsPrimary);
        pointers = await PointersAsync(owner, seed);
        Assert.Equal(new[] { second, other }.Order(), pointers.Where(pointer => pointer.IsPrimary).Select(pointer => pointer.Id).Order());

        // Back to the first one, and then it is retired: nothing takes over by itself, and a retired one cannot be primary.
        await ChangeAsync(owner, seed, first, "primary");
        await ChangeAsync(owner, seed, first, "retire");
        Assert.Equal(other, Assert.Single(await PointersAsync(owner, seed), pointer => pointer.IsPrimary).Id);
        using var refused = await owner.PostAsync($"{seed.Coordination}/codebase-targets/{first}/primary", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }

    [Fact]
    public async Task Only_an_owner_or_admin_of_the_project_changes_its_pointers()
    {
        var seed = await SeedAsync();
        var elsewhere = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var member = Person(seed, seed.Member);
        using var workspaceOwner = Person(seed, seed.WorkspaceOwner);
        using var stranger = Person(elsewhere, elsewhere.WorkspaceOwner);
        using var agent = Agent(seed);
        var id = await RegisterAsync(owner, seed, First);

        foreach (var action in new[] { "retire", "restore", "primary" })
        {
            var path = $"{seed.Coordination}/codebase-targets/{id}/{action}";
            Assert.Equal(HttpStatusCode.NotFound, (await member.PostAsync(path, null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync(path, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsync(path, null)).StatusCode);
            // The right person, but a pointer of another project.
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"{elsewhere.Coordination}/codebase-targets/{id}/{action}", null)).StatusCode);
        }
        Assert.Equal("Accepted", Assert.Single(await PointersAsync(member, seed)).State);
        Assert.Equal("Retired", (await ChangeAsync(workspaceOwner, seed, id, "retire")).State);
    }

    [Fact]
    public async Task Change_sets_and_the_queue_come_with_their_work_and_links_that_can_be_trusted()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var member = Person(seed, seed.Member);
        using var agent = Agent(seed);
        using var reader = Agent(seed, seed.Planner);
        var pointer = new CodebaseTargetId(await RegisterAsync(owner, seed, First));
        var (package, campaign) = Package(seed, "checkout");
        var (other, otherCampaign) = Package(seed, "search");
        ChangeSet Report(WorkPackage work, CodebaseTargetId target, string providerRef, string sha) =>
            ChangeSet.Record(seed.Tenant.Id, seed.Project.Id, work.Id, target, providerRef, sha, ["src/Shop/Cart.cs"]);
        var reported = Report(package, pointer, "github:pr/42", Second);
        var odd = Report(package, pointer, "https://evil.example/pull/42", "not-a-sha");
        var unknown = Report(other, new CodebaseTargetId(Guid.NewGuid()), "github:pr/7", Second);
        var queued = IntegrationQueueItem.Enqueue(seed.Tenant.Id, seed.Project.Id, reported.Id, Guid.NewGuid().ToString());
        await InDatabaseAsync(async db => { db.AddRange(campaign, otherCampaign, package, other, reported, odd, unknown, queued); await db.SaveChangesAsync(); });

        var all = (await member.GetFromJsonAsync<ChangeSetResponse[]>($"{seed.Coordination}/change-sets", Json))!;
        Assert.Equal(3, all.Length);
        var shown = all.Single(row => row.Id == reported.Id.Value);
        Assert.Equal(("checkout", "acme/shop", "main"), (shown.PackageKey, shown.RepositoryId, shown.TargetBranch));
        Assert.Equal($"https://github.com/acme/shop/commit/{Second}", shown.CommitUrl);
        Assert.Equal("https://github.com/acme/shop/pull/42", shown.PullRequestUrl);
        Assert.Equal(["src/Shop/Cart.cs"], shown.ChangedPaths);
        // An agent can write anything in a change set. Nothing it wrote becomes a link unless it is a commit or a pull request.
        Assert.Equal((null, null), (all.Single(row => row.Id == odd.Id.Value).CommitUrl, all.Single(row => row.Id == odd.Id.Value).PullRequestUrl));
        Assert.Equal((null, null), (all.Single(row => row.Id == unknown.Id.Value).RepositoryId, all.Single(row => row.Id == unknown.Id.Value).CommitUrl));

        var one = (await member.GetFromJsonAsync<ChangeSetResponse[]>($"{seed.Coordination}/change-sets?workPackageId={other.Id.Value}", Json))!;
        Assert.Equal(unknown.Id.Value, Assert.Single(one).Id);
        var item = Assert.Single((await member.GetFromJsonAsync<IntegrationQueueItemResponse[]>($"{seed.Coordination}/integration-queue", Json))!);
        Assert.Equal(("Queued", "checkout", Second), (item.Status, item.ChangeSet!.PackageKey, item.ChangeSet.CommitSha));

        // Agents need the grant the other coordination routes ask for, and nobody reads another project's lists.
        var elsewhere = await SeedAsync();
        using var stranger = Person(elsewhere, elsewhere.WorkspaceOwner);
        foreach (var list in new[] { "change-sets", "integration-queue" })
        {
            Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"{seed.Coordination}/{list}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync($"{seed.Coordination}/{list}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{seed.Coordination}/{list}")).StatusCode);
            Assert.Equal("[]", await stranger.GetStringAsync($"{elsewhere.Coordination}/{list}"));
        }
    }

    [Fact]
    public async Task Rule08_A_pull_request_is_ready_only_when_everything_was_seen()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var agent = Agent(seed);
        var pointer = new CodebaseTargetId(await RegisterAsync(owner, seed, First));
        var (package, campaign) = Package(seed, "checkout");
        const string branch = "devweave/checkout-1f3a9c2e";
        TaskLease Lease(WorkPackage work, string name)
        {
            var lease = TaskLease.Acquire(seed.Tenant.Id, seed.Project.Id, work.Id, RuntimeId.New(), "src/Shop", 1, TimeSpan.FromMinutes(30));
            lease.WorksOn(name);
            return lease;
        }
        var connection = RepositoryConnection.Connect(seed.Tenant.Id, seed.Project.Id, "Acme/Shop", "protected", seed.ProjectOwner.Id);
        PullRequest Pull(int number, string name, string sha, PullRequestState state = PullRequestState.Open) =>
            PullRequest.See(connection, new(number, "", name, sha, state, DateTimeOffset.UtcNow), []);
        var pull = Pull(7, branch, First);
        await InDatabaseAsync(async db => { db.AddRange(campaign, package, Lease(package, branch), connection, pull, Pull(8, "feature/my-own", First), Pull(9, branch, Second, PullRequestState.Merged)); await db.SaveChangesAsync(); });
        async Task<MergeReadinessResponse> ReadAsync() => Assert.Single((await owner.GetFromJsonAsync<MergeReadinessResponse[]>($"{seed.Route}/source-control/merge-readiness", Json))!);
        static string Missing(MergeReadinessResponse answer) => string.Join(",", answer.Asks.Where(ask => !ask.Met).Select(ask => ask.Ask));

        // People's own pull requests and merged ones are left out. Nobody reported or accepted anything yet.
        var first = await ReadAsync();
        Assert.Equal((7, "Build checkout", "https://github.com/Acme/Shop/pull/7", false, "Reported,Accepted"), (first.Number, first.Objective, first.Url, first.Ready, Missing(first)));

        async Task<IntegrationQueueItem> AcceptAsync(string sha)
        {
            var changeSet = ChangeSet.Record(seed.Tenant.Id, seed.Project.Id, package.Id, pointer, "github:pr/7", sha, []);
            var item = IntegrationQueueItem.Enqueue(seed.Tenant.Id, seed.Project.Id, changeSet.Id, Guid.NewGuid().ToString());
            item.Decide(true, "Accepted", 0);
            await InDatabaseAsync(async db => { db.AddRange(changeSet, item); await db.SaveChangesAsync(); });
            return item;
        }
        await AcceptAsync(Second);
        await InDatabaseAsync(async db =>
        {
            db.Add(WorkPackageWorkthrough.Record(seed.Tenant.Id, seed.Project.Id, package.Id, seed.ProjectOwner.Id, WorkthroughKind.Succeeded, "Done", "It works"));
            await db.SaveChangesAsync();
        });
        var earlier = await ReadAsync();
        Assert.Equal("Accepted", Missing(earlier));
        Assert.Contains("accepted an earlier commit", earlier.Asks.Single(ask => ask.Ask == "Accepted").Says);

        // A rule about pushes counts once it is on. What was noted before a person accepted the newest commit was looked at.
        SourceControlFinding Note(string sha, FindingOutcome outcome, int minutesAgo) => SourceControlFinding.Note(connection, AgentControl.LeaseScope, ControlMode.Watch, outcome,
            branch, sha, package.Id, null, null, $"Noted about {sha[..1]}.", DateTimeOffset.UtcNow.AddMinutes(-minutesAgo));
        await InDatabaseAsync(async db => { db.Add(Note(Second, FindingOutcome.Flagged, 10)); await db.SaveChangesAsync(); });
        Assert.DoesNotContain(earlier.Asks, ask => ask.Ask == "KeepsToRules");
        await InDatabaseAsync(async db =>
        {
            db.Add(SourceControlPolicy.Next(seed.Tenant.Id, seed.Project.Id, null, new Dictionary<AgentControl, ControlMode> { [AgentControl.LeaseScope] = ControlMode.Watch }, seed.ProjectOwner.Id, "Try it"));
            await db.SaveChangesAsync();
        });
        Assert.Equal("Accepted,KeepsToRules", Missing(await ReadAsync()));
        await AcceptAsync(First[..8]);
        var ready = await ReadAsync();
        Assert.Equal((true, false, 4), (ready.Ready, ready.Draft, ready.Asks.Count));

        // DevWeave never says yes to what it cannot tell, and never to work that was stopped.
        await InDatabaseAsync(async db => { db.Add(Note(First, FindingOutcome.Unknown, 5)); await db.SaveChangesAsync(); });
        Assert.Equal("KeepsToRules", Missing(await ReadAsync()));
        await InDatabaseAsync(async db =>
        {
            (await db.ExecutionCampaigns.SingleAsync(row => row.Id == campaign.Id)).Suspend();
            await db.SaveChangesAsync();
        });
        Assert.Equal("OnPlan,KeepsToRules", Missing(await ReadAsync()));

        var elsewhere = await SeedAsync();
        using var stranger = Person(elsewhere, elsewhere.WorkspaceOwner);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{seed.Route}/source-control/merge-readiness")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"{seed.Route}/source-control/merge-readiness")).StatusCode);
    }

    [Fact]
    public async Task Rule08_What_GitHub_says_about_a_merge_is_shown_beside_what_people_recorded()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        var pointer = new CodebaseTargetId(await RegisterAsync(owner, seed, First));
        var (package, campaign) = Package(seed, "checkout");
        var connection = RepositoryConnection.Connect(seed.Tenant.Id, seed.Project.Id, "Acme/Shop", "protected", seed.ProjectOwner.Id);
        var other = RepositoryConnection.Connect(seed.Tenant.Id, seed.Project.Id, "acme/admin", "protected", seed.ProjectOwner.Id);
        var changeSet = ChangeSet.Record(seed.Tenant.Id, seed.Project.Id, package.Id, pointer, "github:pr/7", First[..7], []);
        var unknown = ChangeSet.Record(seed.Tenant.Id, seed.Project.Id, package.Id, pointer, "github:pr/8", Second, []);
        PullRequest Pull(RepositoryConnection of, int number, PullRequestState state, string sha = First) => PullRequest.See(of, new(number, "", $"b{number}", sha, state, DateTimeOffset.UtcNow), []);
        await InDatabaseAsync(async db =>
        {
            db.AddRange(campaign, package, connection, other, changeSet, unknown, Pull(connection, 6, PullRequestState.Closed), Pull(connection, 7, PullRequestState.Merged), Pull(other, 1, PullRequestState.Merged, Second),
                IntegrationQueueItem.Enqueue(seed.Tenant.Id, seed.Project.Id, changeSet.Id, Guid.NewGuid().ToString()), IntegrationQueueItem.Enqueue(seed.Tenant.Id, seed.Project.Id, unknown.Id, Guid.NewGuid().ToString()));
            await db.SaveChangesAsync();
        });

        var items = (await owner.GetFromJsonAsync<IntegrationQueueItemResponse[]>($"{seed.Coordination}/integration-queue", Json))!;
        var told = items.Single(item => item.ChangeSet!.Id == changeSet.Id.Value);
        Assert.Equal(("Queued", "Merged", 7, "https://github.com/Acme/Shop/pull/7"), (told.Status, told.OnGitHub!.State, told.OnGitHub.Number, told.OnGitHub.Url));
        // The same commit in another repository is another story.
        Assert.Null(items.Single(item => item.ChangeSet!.Id == unknown.Id.Value).OnGitHub);
    }

    [Fact]
    public async Task A_push_belongs_to_the_newest_lease_of_its_branch()
    {
        var seed = await SeedAsync();
        TaskLease Lease(int minutesAgo)
        {
            var lease = TaskLease.Acquire(seed.Tenant.Id, seed.Project.Id, WorkPackageId.New(), RuntimeId.New(), "src", minutesAgo, TimeSpan.FromMinutes(30));
            lease.WorksOn("devweave/W-1-1f3a9c2e");
            return lease;
        }
        var (old, next) = (Lease(1), Lease(2));
        old.Revoke();
        await InDatabaseAsync(async db =>
        {
            // The older one is written last, so that the order of the table does not help.
            db.Add(next);
            await db.SaveChangesAsync();
            db.Add(old);
            db.Entry(old).Property(nameof(TaskLease.CreatedAt)).CurrentValue = DateTimeOffset.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
        });
        using var scope = _server.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().TenantId = seed.Tenant.Id.Value;
        Assert.Equal(next.Id, (await scope.ServiceProvider.GetRequiredService<ICoordinationRepository>().GetLeaseByBranchAsync(seed.Tenant.Id, seed.Project.Id, "devweave/W-1-1f3a9c2e"))!.Id);
    }

    [Fact]
    public async Task People_record_each_step_of_an_integration_and_can_say_no()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var agent = Agent(seed);
        var (package, campaign) = Package(seed, "checkout");
        var changeSet = ChangeSet.Record(seed.Tenant.Id, seed.Project.Id, package.Id, new CodebaseTargetId(Guid.NewGuid()), "github:pr/42", Second, []);
        var item = IntegrationQueueItem.Enqueue(seed.Tenant.Id, seed.Project.Id, changeSet.Id, Guid.NewGuid().ToString());
        await InDatabaseAsync(async db => { db.AddRange(campaign, package, changeSet, item); await db.SaveChangesAsync(); });
        var path = $"{seed.Coordination}/integration-queue/{item.Id.Value}";

        using (var reviewed = await owner.PostAsJsonAsync($"{path}/stage", new { stage = "Reviewed", note = "Read it, looks right." }))
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
        // Notes pass the content policy as well.
        using (var secret = await owner.PostAsJsonAsync($"{path}/stage", new { stage = "Tested", note = "Ran it with password=hunter2" }))
            Assert.Equal(HttpStatusCode.BadRequest, secret.StatusCode);
        using (var silent = await owner.PostAsJsonAsync($"{path}/reject", new { reason = " " }))
            Assert.Equal(HttpStatusCode.BadRequest, silent.StatusCode);
        using (var byAgent = await agent.PostAsJsonAsync($"{path}/reject", new { reason = "I prefer mine." }))
            Assert.Equal(HttpStatusCode.Forbidden, byAgent.StatusCode);

        using (var rejected = await owner.PostAsJsonAsync($"{path}/reject", new { reason = "The total is wrong." }))
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var shown = Assert.Single((await owner.GetFromJsonAsync<IntegrationQueueItemResponse[]>($"{seed.Coordination}/integration-queue", Json))!);
        Assert.Equal(("Rejected", "Rejected: The total is wrong."), (shown.Status, shown.Outcome));
        Assert.NotNull(shown.DecidedAt);

        // A decision is final, and the answer says so instead of failing.
        foreach (var (step, body) in new (string, object)[] { ("reject", new { reason = "Again." }), ("decide", new { expectedFence = 0 }), ("stage", new { stage = "Merged", note = "Late." }) })
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync($"{path}/{step}", body)).StatusCode);

        await InDatabaseAsync(async db =>
        {
            var steps = await db.AuditLogs.Where(row => row.TenantId == seed.Tenant.Id && row.ResourceType == "IntegrationQueueItem").OrderBy(row => row.OccurredAt).ToListAsync();
            Assert.Equal(["integration.stage_recorded", "integration.rejected"], steps.Select(row => row.Action));
            Assert.All(steps, row => Assert.Equal(seed.ProjectOwner.Id, row.ActorId));
            Assert.Contains("Read it, looks right.", steps[0].MetadataJson);
        });
    }

    [Fact]
    public async Task An_agent_reads_what_became_of_the_integrations_of_its_work()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var agent = Agent(seed);
        var (package, campaign) = Package(seed, "checkout");
        var (other, otherCampaign) = Package(seed, "search");
        ChangeSet Report(WorkPackage work, string sha) =>
            ChangeSet.Record(seed.Tenant.Id, seed.Project.Id, work.Id, new CodebaseTargetId(Guid.NewGuid()), "github:pr/42", sha, []);
        var changeSet = Report(package, First);
        var better = Report(package, Second);
        var unrelated = Report(other, Second);
        var elsewhere = IntegrationQueueItem.Enqueue(seed.Tenant.Id, seed.Project.Id, unrelated.Id, Guid.NewGuid().ToString());
        // The agent did this work: it held the lease, and has let go of it.
        var runtime = AgentRuntimeInstance.Register(seed.Tenant.Id, seed.Project.Id, seed.Agent.Id, Guid.NewGuid().ToString("N"), "laptop", "1.0");
        var lease = TaskLease.Acquire(seed.Tenant.Id, seed.Project.Id, package.Id, runtime.Id, "src/shop", 1, TimeSpan.FromMinutes(5));
        lease.Release(1);
        await InDatabaseAsync(async db =>
        {
            db.AddRange(campaign, otherCampaign, package, other, changeSet, better, unrelated, elsewhere, runtime, lease);
            await db.SaveChangesAsync();
        });
        async Task<JsonElement[]> ReadAsync() =>
            McpJson.Payload(await ToolAsync(agent, seed, "get_work_status", new { workPackageId = package.Id.Value })).GetProperty("integrations").EnumerateArray().ToArray();
        async Task<Guid> RequestAsync(ChangeSet what, string key) => McpJson.Payload(await ToolAsync(agent, seed, "request_integration",
            new { changeSetId = what.Id.Value, idempotencyKey = key })).GetProperty("queueItemId").GetGuid();

        Assert.Empty(await ReadAsync());
        var key = Guid.NewGuid().ToString();
        var id = await RequestAsync(changeSet, key);
        var waiting = Assert.Single(await ReadAsync());
        Assert.Equal((id, "Queued", First), (waiting.GetProperty("queueItemId").GetGuid(), waiting.GetProperty("status").GetString(), waiting.GetProperty("commitSha").GetString()));

        // The person says why, and the agent reads it.
        using (var rejected = await owner.PostAsJsonAsync($"{seed.Coordination}/integration-queue/{id}/reject", new { reason = "The total is wrong." }))
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var decided = Assert.Single(await ReadAsync());
        Assert.Equal(("Rejected", "Rejected: The total is wrong."), (decided.GetProperty("status").GetString(), decided.GetProperty("outcome").GetString()));
        Assert.Equal(JsonValueKind.String, decided.GetProperty("decidedAt").ValueKind);

        // The old key only returns what was decided. A better change set needs a new one, and then comes first.
        Assert.Equal(id, await RequestAsync(better, key));
        var next = await RequestAsync(better, Guid.NewGuid().ToString());
        Assert.Equal([next, id], (await ReadAsync()).Select(row => row.GetProperty("queueItemId").GetGuid()));

        // The REST route says the same, and the list of packages too.
        var status = await owner.GetFromJsonAsync<JsonElement>($"{seed.Coordination}/packages/{package.Id.Value}/status");
        Assert.Equal([next, id], status.GetProperty("integrations").EnumerateArray().Select(row => row.GetProperty("queueItemId").GetGuid()));
        var listed = McpJson.Payload(await ToolAsync(agent, seed, "list_work_packages", new { campaignId = campaign.Id.Value }));
        Assert.Equal(2, Assert.Single(listed.GetProperty("workPackages").EnumerateArray()).GetProperty("integrations").GetArrayLength());
    }

    [Fact]
    public async Task Owners_and_admins_set_the_rules_for_agents_and_every_version_stays_readable()
    {
        var seed = await SeedAsync();
        var elsewhere = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var member = Person(seed, seed.Member);
        using var stranger = Person(elsewhere, elsewhere.WorkspaceOwner);
        using var agent = Agent(seed);

        // Nobody set anything, so everything is off, and only what is built is offered.
        var none = await RulesAsync(member, seed);
        Assert.Equal(0, none.Version);
        Assert.Equal(9, none.Controls.Count);
        Assert.All(none.Controls, control => Assert.Equal("Off", control.Mode));
        Assert.Equal(["Off", "Watch", "Enforce"], none.Controls.Single(control => control.Control == "AgentPointers").Modes);
        Assert.All(none.Controls.Where(control => control.Modes.Count == 1), control => Assert.False(string.IsNullOrEmpty(control.Needs)));

        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(member, seed, 0, "AgentPointers", "Watch")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(stranger, seed, 0, "AgentPointers", "Watch")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(agent, seed, 0, "AgentPointers", "Watch")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{seed.Route}/source-control/policy")).StatusCode);

        using (var set = await SetAsync(owner, seed, 0, "AgentPointers", "Watch", "We want to see what agents add."))
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        // Somebody who still looks at the version before does not overwrite this one.
        using (var late = await SetAsync(owner, seed, 0, "AgentPointers", "Enforce"))
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        foreach (var (control, mode, reason) in new[]
                 {
                     ("AgentPointers", "Watch", "No change."), ("AgentPointers", "Enforce", " "), ("AgentPointers", "Enforce", "password=hunter2"),
                     ("AgentPointers", "2", "A number."), ("Everything", "Watch", "No such control."), ("MergeCheck", "Enforce", "Not built."), ("PushAccess", "Watch", "Not built."),
                 })
        {
            using var refused = await SetAsync(owner, seed, 1, control, mode, reason);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
        using (var set = await SetAsync(owner, seed, 1, "AgentPointers", "Off", "Too much to look at."))
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);

        var now = await RulesAsync(member, seed);
        Assert.Equal([(2, "Too much to look at."), (1, "We want to see what agents add.")], now.History.Select(version => (version.Version, version.Reason)));
        Assert.Empty(now.History[0].Modes);
        Assert.Equal("Watch", now.History[1].Modes["AgentPointers"]);
        Assert.Equal(seed.ProjectOwner.Id.Value, now.History[1].ChangedBy);
        Assert.Equal(0, (await RulesAsync(stranger, elsewhere)).Version);
        await InDatabaseAsync(async db => Assert.Equal(2, await db.AuditLogs.CountAsync(row => row.TenantId == seed.Tenant.Id && row.Action == "project.source_control_rules.changed")));
    }

    [Fact]
    public async Task What_an_agent_adds_is_marked_or_waits_as_the_project_chose()
    {
        var seed = await SeedAsync();
        using var owner = Person(seed, seed.ProjectOwner);
        using var member = Person(seed, seed.Member);
        using var agent = Agent(seed);
        async Task<JsonElement> AddAsync(string sha, string repository = "acme/shop") => McpJson.Payload(await ToolAsync(agent, seed, "register_codebase_target",
            new { provider = "github", repositoryId = repository, targetBranch = "main", baseCommitSha = sha }));
        async Task<JsonElement> ToldAsync() => McpJson.Payload(await ToolAsync(agent, seed, "get_source_control_rules", new { }));

        // Off: at once, and the first one is primary, as always.
        Assert.Equal("Accepted", (await AddAsync(First, "acme/admin")).GetProperty("state").GetString());
        Assert.Empty((await ToldAsync()).GetProperty("rules").EnumerateArray());
        Assert.False(Assert.Single(await PointersAsync(owner, seed)).NeedsLook);

        // Watch: at once as well, with a mark until somebody says it is fine.
        (await SetAsync(owner, seed, 0, "AgentPointers", "Watch")).EnsureSuccessStatusCode();
        var marked = (await AddAsync(Second, "acme/admin")).GetProperty("id").GetGuid();
        var shown = (await PointersAsync(owner, seed)).Single(pointer => pointer.Id == marked);
        Assert.Equal((true, seed.Agent.Id.Value), (shown.NeedsLook, shown.AddedByAgent));
        Assert.False((await ChangeAsync(owner, seed, marked, "accept")).NeedsLook);

        // Enforce: it waits. No campaign starts from it, agents are not shown it, and it is primary only once it is accepted.
        (await SetAsync(owner, seed, 1, "AgentPointers", "Enforce")).EnsureSuccessStatusCode();
        Assert.Contains("waits until an Owner or Admin accepts it", Assert.Single((await ToldAsync()).GetProperty("rules").EnumerateArray()).GetString());
        var added = await AddAsync(First);
        Assert.Equal("Proposed", added.GetProperty("state").GetString());
        Assert.Contains("waits until an Owner or Admin", added.GetProperty("note").GetString());
        var id = added.GetProperty("id").GetGuid();
        Assert.Equal(id, (await AddAsync(First)).GetProperty("id").GetGuid());
        Assert.DoesNotContain(await PointersAsync(owner, seed), pointer => pointer.Id == id);
        Assert.False((await PointersAsync(owner, seed, withRetired: true)).Single(pointer => pointer.Id == id).IsPrimary);
        var baseline = PlanBaseline.Lock(seed.Tenant.Id, seed.Project.Id, "Sell cakes", [Guid.NewGuid()], [], [], 1);
        await InDatabaseAsync(async db => { db.Add(baseline); await db.SaveChangesAsync(); });
        using (var refused = await owner.PostAsJsonAsync($"{seed.Coordination}/campaigns", new CampaignDraft(baseline.Id.Value, [id], "Build the shop", "Mediated", Guid.NewGuid().ToString()), Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("waits until an Owner or Admin accepts it", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync($"{seed.Coordination}/codebase-targets/{id}/primary", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.PostAsync($"{seed.Coordination}/codebase-targets/{id}/accept", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsync($"{seed.Coordination}/codebase-targets/{id}/accept", null)).StatusCode);
        var accepted = await ChangeAsync(owner, seed, id, "accept");
        Assert.Equal(("Accepted", true), (accepted.State, accepted.IsPrimary));
        using (var started = await owner.PostAsJsonAsync($"{seed.Coordination}/campaigns", new CampaignDraft(baseline.Id.Value, [id], "Build the shop", "Mediated", Guid.NewGuid().ToString()), Json))
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);

        // Declining retires it, and then the agent is told no. The rule is not about people.
        var declined = (await AddAsync(Second)).GetProperty("id").GetGuid();
        Assert.Equal("Retired", (await ChangeAsync(owner, seed, declined, "retire")).State);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync($"{seed.Coordination}/codebase-targets/{declined}/accept", null)).StatusCode);
        var byHand = await RegisterAsync(owner, seed, First, "acme/blog");
        Assert.Equal((null, false), ((await PointersAsync(owner, seed)).Single(pointer => pointer.Id == byHand).AddedByAgent, (await PointersAsync(owner, seed)).Single(pointer => pointer.Id == byHand).NeedsLook));
    }

    private static async Task<SourceControlRulesResponse> RulesAsync(HttpClient client, Seed seed) =>
        (await client.GetFromJsonAsync<SourceControlRulesResponse>($"{seed.Route}/source-control/policy", Json))!;

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, Seed seed, int version, string control, string mode, string reason = "Because we agreed on it.") =>
        client.PutAsJsonAsync($"{seed.Route}/source-control/policy", new ChangeSourceControlRulesRequest(version, new Dictionary<string, string> { [control] = mode }, reason), Json);

    [Fact]
    public async Task References_are_for_the_project_and_the_registry_is_for_workspace_admins_who_never_see_a_typed_credential()
    {
        var seed = await SeedAsync();
        var elsewhere = await SeedAsync();
        using var workspaceOwner = Person(seed, seed.WorkspaceOwner);
        using var owner = Person(seed, seed.ProjectOwner);
        using var member = Person(seed, seed.Member);
        using var stranger = Person(elsewhere, elsewhere.WorkspaceOwner);
        using var agent = Agent(seed);

        using (var added = await owner.PostAsJsonAsync($"{seed.Route}/references", new AddProjectReferenceRequest(ProjectReferenceType.Repository, "acme/shop", "https://github.com/acme/shop"), Json))
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        Assert.Equal("acme/shop", Assert.Single((await member.GetFromJsonAsync<ProjectReferenceResponse[]>($"{seed.Route}/references", Json))!).ExternalId);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{seed.Route}/references")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"{seed.Route}/references")).StatusCode);

        using (var connected = await owner.PostAsJsonAsync($"{seed.Route}/repositories", new ConnectRepositoryRequest("acme/shop")))
            Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
        await InDatabaseAsync(async db =>
        {
            db.AddRange(Integration.Connect(seed.Tenant.Id, "github", $"project:{seed.Project.Id.Value}/repo:acme/pasted", "ghp_somebodyPastedTheTokenItself"),
                Integration.Connect(seed.Tenant.Id, "slack", "workspace", "vault:slack"));
            await db.SaveChangesAsync();
        });

        var registry = $"/tenants/{seed.Tenant.Id.Value}/integrations";
        var body = await workspaceOwner.GetStringAsync($"{registry}?projectId={seed.Project.Id.Value}");
        var entries = JsonSerializer.Deserialize<IntegrationEntryResponse[]>(body, Json)!;
        Assert.Equal([null, true], entries.Select(entry => entry.CredentialReference?.StartsWith("repository-connection:")));
        Assert.DoesNotContain("ghp_", body);
        Assert.Equal(3, (await workspaceOwner.GetFromJsonAsync<IntegrationEntryResponse[]>(registry, Json))!.Length);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(registry)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(registry)).StatusCode);
        Assert.Equal("[]", await stranger.GetStringAsync($"/tenants/{elsewhere.Tenant.Id.Value}/integrations?projectId={seed.Project.Id.Value}"));
    }

    private static (WorkPackage Package, ExecutionCampaign Campaign) Package(Seed seed, string key)
    {
        var baseline = Guid.NewGuid();
        var campaign = ExecutionCampaign.Create(seed.Tenant.Id, seed.Project.Id, baseline, "Build the shop", "Mediated");
        return (WorkPackage.Create(seed.Tenant.Id, seed.Project.Id, campaign.Id, baseline, key, $"Build {key}"), campaign);
    }

    private static async Task<Guid> RegisterAsync(HttpClient client, Seed seed, string sha, string repository = "acme/shop")
    {
        using var response = await client.PostAsJsonAsync($"{seed.Coordination}/codebase-targets", new CodebaseTargetDraft("github", repository, "main", sha), Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<CodebaseTargetView> ChangeAsync(HttpClient client, Seed seed, Guid id, string action)
    {
        using var response = await client.PostAsync($"{seed.Coordination}/codebase-targets/{id}/{action}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CodebaseTargetView>(Json))!;
    }

    private static async Task<CodebaseTargetView[]> PointersAsync(HttpClient client, Seed seed, bool withRetired = false) =>
        (await client.GetFromJsonAsync<CodebaseTargetView[]>($"{seed.Coordination}/codebase-targets{(withRetired ? "?includeRetired=true" : "")}", Json))!;

    private static async Task<JsonElement> ToolAsync(HttpClient agent, Seed seed, string name, object arguments)
    {
        using var response = await agent.PostAsJsonAsync($"{seed.Route}/mcp/rpc", new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name, arguments }));
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private HttpClient Person(Seed seed, Principal person)
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IdentityTestFactory.IssueTestOidcToken(seed.Tenant.Id.Value, person.Id.Value));
        return client;
    }

    private HttpClient Agent(Seed seed, Principal? agent = null)
    {
        var client = _server.CreateClient();
        var token = IdentityTestFactory.IssueAgentToken(_server.Services, seed.Tenant.Id.Value, (agent ?? seed.Agent).Id.Value);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task InDatabaseAsync(Func<DevWeaveDbContext, Task> look)
    {
        using var scope = _factory.Services.CreateScope();
        await look(scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>());
    }

    private async Task<Seed> SeedAsync()
    {
        var tenant = Tenant.Create($"Source control {Guid.NewGuid():N}");
        Principal Create(string name, PrincipalType type) => Principal.Create(tenant.Id, $"{name}-{Guid.NewGuid():N}@example.test", type);
        Membership InWorkspace(Principal person, MembershipRole role)
        {
            var membership = Membership.Invite(tenant.Id, person.Id, role);
            membership.Activate();
            return membership;
        }
        var workspaceOwner = Create("workspace-owner", PrincipalType.Human);
        var projectOwner = Create("project-owner", PrincipalType.Human);
        var member = Create("member", PrincipalType.Human);
        var agent = Create("agent", PrincipalType.AiAgent);
        var planner = Create("planner", PrincipalType.AiAgent);
        var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
        var project = Project.Create(tenant.Id, "Shop", Guid.NewGuid().ToString("N"), null, profile.Id, projectOwner.Id);
        AgentGrant Allow(Principal who, AgentCapability capability)
        {
            var grant = AgentGrant.Propose(tenant.Id, project.Id, who.Id, capability, null, Classification.Internal);
            grant.Approve(projectOwner.Id);
            return grant;
        }
        await InDatabaseAsync(async db =>
        {
            db.AddRange(tenant, workspaceOwner, projectOwner, member, agent, planner, profile, project,
                InWorkspace(workspaceOwner, MembershipRole.Owner), InWorkspace(projectOwner, MembershipRole.Member), InWorkspace(member, MembershipRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, projectOwner.Id, ProjectRole.Owner),
                ProjectMembership.Grant(tenant.Id, project.Id, member.Id, ProjectRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, agent.Id, ProjectRole.Member),
                AgentCredential.Issue(tenant.Id, agent.Id, "test", "hashed-test-secret", null),
                Allow(agent, AgentCapability.ReadKnowledge), Allow(agent, AgentCapability.WriteKnowledge), Allow(agent, AgentCapability.ExecuteWorkflow),
                Allow(planner, AgentCapability.ReadKnowledge));
            await db.SaveChangesAsync();
        });
        return new Seed(tenant, project, workspaceOwner, projectOwner, member, agent, planner);
    }

    private sealed record Seed(Tenant Tenant, Project Project, Principal WorkspaceOwner, Principal ProjectOwner, Principal Member, Principal Agent, Principal Planner)
    {
        public string Route => $"/tenants/{Tenant.Id.Value}/projects/{Project.Id.Value}";
        public string Coordination => $"{Route}/coordination";
    }
}
