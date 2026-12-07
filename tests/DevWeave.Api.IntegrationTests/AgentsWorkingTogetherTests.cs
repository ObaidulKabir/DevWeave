using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Lifecycle;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Api.IntegrationTests;

/// <summary>Several agents on one project, and what each of them is told when a person or another agent changes something.</summary>
public sealed class AgentsWorkingTogetherTests(IdentityTestFactory factory) : IClassFixture<IdentityTestFactory>, IDisposable
{
    private readonly LimitedServer _server = new(factory);

    public void Dispose() => _server.Dispose();

    private static string[] Texts(JsonElement element, string name) => element.GetProperty(name).EnumerateArray().Select(entry => entry.GetString()!).ToArray();

    [Fact]
    public async Task An_agent_stops_when_a_person_cancels_its_work_and_nobody_else_is_given_it()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        var (first, second) = (await _server.ExecutionAgentAsync(project), await _server.ExecutionAgentAsync(project));
        await project.CreateWorkAsync(owner, "X-1");
        await first.TakeAsync("X-1");

        Assert.Equal(HttpStatusCode.OK, await project.CancelAsync(owner, "X-1", "We do not need labels."));

        var told = await first.RefusedAsync("heartbeat_work_item", new { key = "X-1", note = "Still building" });
        Assert.StartsWith("-32009 A person cancelled this work: \"We do not need labels.\"", told);
        Assert.StartsWith("-32009 A person cancelled", await first.RefusedAsync("report_work_item", new { key = "X-1", state = "Completed", reason = "Built it" }));
        var after = await project.WorkAsync(owner, "X-1");
        Assert.Equal((PlannedWorkState.Cancelled, ReportedExecutionState.NotStarted, "None"), (after.PlannedState, after.ReportedState, after.Claim!.State));
        Assert.False((await second.ClaimAsync()).GetProperty("claimed").GetBoolean());

        // Cancelled before this was put right, the work can still say that somebody is building it, and be long overdue.
        await _server.InDatabaseAsync(db => db.WorkItems.Where(item => item.ProjectId == project.Project.Id).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.ReportedState, ReportedExecutionState.InProgress).SetProperty(item => item.ReportedBy, first.Principal.Id)
            .SetProperty(item => item.EstimatedFinishBy, DateTimeOffset.UtcNow.AddMinutes(-30))));
        var claim = await second.ClaimAsync();
        Assert.False(claim.GetProperty("claimed").GetBoolean());
        Assert.Empty(Texts(claim, "needsAttention"));
        Assert.Contains("cancelled", await first.RefusedAsync("heartbeat_work_item", new { key = "X-1", note = "Still building" }));
    }

    [Fact]
    public async Task Work_that_waits_for_cancelled_work_waits_for_a_person_and_goes_on_when_they_say_so()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        using var member = _server.Person(project, project.Member);
        var agent = await _server.ExecutionAgentAsync(project);
        var first = await project.CreateWorkAsync(owner, "D-1");
        await project.CreateWorkAsync(owner, "D-2", first.Id);

        Assert.Equal(HttpStatusCode.Conflict, await project.DecideAsync(owner, "D-2", "go-on", "It can wait."));
        await project.CancelAsync(owner, "D-1", "Not now.");
        var claim = await agent.ClaimAsync();
        Assert.False(claim.GetProperty("claimed").GetBoolean());
        Assert.Equal(["D-2"], Texts(claim, "needsAttention"));

        Assert.Equal(HttpStatusCode.NotFound, await project.DecideAsync(member, "D-2", "go-on", "I say so."));
        Assert.Equal(HttpStatusCode.OK, await project.DecideAsync(owner, "D-2", "go-on", "We type it in by hand."));
        // What it was to wait for stays on record. It only no longer counts.
        var goingOn = await project.WorkAsync(owner, "D-2");
        Assert.Equal([first.Id], goingOn.DependsOn);
        Assert.Equal([first.Id], goingOn.GoesOnWithout);
        Assert.Equal(HttpStatusCode.Conflict, await project.DecideAsync(owner, "D-2", "go-on", "Again."));
        var taken = await agent.TakeAsync("D-2");
        Assert.Contains("decided that it goes on Without D-1. We type it in by hand.",
            taken.GetProperty("bundle").GetProperty("history").EnumerateArray().Select(entry => $"{entry.GetProperty("what").GetString()} {entry.GetProperty("reason").GetString()}"));
    }

    [Fact]
    public async Task An_agent_learns_that_the_work_below_its_own_was_sent_back()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        var (below, above) = (await _server.ExecutionAgentAsync(project), await _server.ExecutionAgentAsync(project));
        var first = await project.CreateWorkAsync(owner, "E-1");
        await project.CreateWorkAsync(owner, "E-2", first.Id);
        await below.TakeAsync("E-1");
        await below.ReportAsync("E-1", "Completed", "Done.");
        await above.TakeAsync("E-2");
        Assert.Equal(JsonValueKind.Null, (await above.CallAsync("heartbeat_work_item", new { key = "E-2", note = "Building" })).GetProperty("note").ValueKind);

        Assert.Equal(HttpStatusCode.OK, await project.DecideAsync(owner, "E-1", "send-back", "The prices are wrong."));

        const string Expected = "E-1 (\"Build E-1\"), which this work builds on, is no longer finished. A person sent it back: \"The prices are wrong.\"";
        Assert.StartsWith(Expected, (await above.CallAsync("heartbeat_work_item", new { key = "E-2", note = "Building" })).GetProperty("note").GetString());
        Assert.Contains(Texts(await above.CallAsync("get_implementation_bundle", new { key = "E-2" }), "warnings"), warning => warning.StartsWith(Expected, StringComparison.Ordinal));
        Assert.StartsWith(Expected, (await above.ReportAsync("E-2", "Completed", "Done.")).GetProperty("note").GetString());

        // It is put right, and nothing needs to be said any more.
        await below.TakeAsync("E-1");
        await below.ReportAsync("E-1", "Completed", "The prices are right.");
        Assert.DoesNotContain(Texts(await above.CallAsync("get_implementation_bundle", new { key = "E-2" }), "warnings"), warning => warning.StartsWith("E-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_agent_speaks_only_for_its_own_work()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        var (builder, meddler) = (await _server.ExecutionAgentAsync(project), await _server.CombinedAgentAsync(project));
        await project.CreateWorkAsync(owner, "S-1");
        await builder.TakeAsync("S-1");

        Assert.StartsWith("-32009 Another agent has this work", await meddler.RefusedAsync("report_work_item", new { key = "S-1", state = "Completed", reason = "I think it is done" }));
        Assert.Contains("Another agent is building this", await meddler.RefusedAsync("update_work_item_plan_state", new { key = "S-1", state = "Cancelled", reason = "Not needed" }));
        await builder.CallAsync("heartbeat_work_item", new { key = "S-1", note = "Still mine" });

        // Its own report it may take back, for example when the tests fail afterwards.
        await builder.ReportAsync("S-1", "Completed", "Done.");
        await builder.ReportAsync("S-1", "InProgress", "The tests failed on GitHub.");
        await builder.ReportAsync("S-1", "Completed", "Now they pass.");
        Assert.StartsWith("-32009 Another agent", await meddler.RefusedAsync("report_work_item", new { key = "S-1", state = "InProgress", reason = "I know better" }));

        // After a person checked it, opening it again is a person's decision.
        Assert.Equal(HttpStatusCode.OK, await project.DecideAsync(owner, "S-1", "verify", "Tried it."));
        Assert.StartsWith("-32009 A person has already checked this work", await builder.RefusedAsync("report_work_item", new { key = "S-1", state = "InProgress", reason = "One more thing" }));

        // A person may say that work is finished whoever has it, and the agent hears that.
        await project.CreateWorkAsync(owner, "S-2");
        await builder.TakeAsync("S-2");
        var item = await project.WorkAsync(owner, "S-2");
        using var marked = await owner.PostAsJsonAsync($"{project.Route}/work-items/{item.Id}/report", new { state = "Completed", reason = "I did it myself.", expectedVersion = item.Version }, LimitedServer.Json);
        Assert.Equal(HttpStatusCode.OK, marked.StatusCode);
        Assert.Equal("-32009 A person reported it finished already.", await builder.RefusedAsync("heartbeat_work_item", new { key = "S-2", note = "Building" }));
    }

    [Fact]
    public async Task Work_that_agents_keep_giving_back_goes_to_a_person_who_can_offer_it_again()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        var agents = new[] { await _server.ExecutionAgentAsync(project), await _server.ExecutionAgentAsync(project) };
        await project.CreateWorkAsync(owner, "G-1");

        // An agent that only stops says nothing about the work.
        for (var i = 0; i < 4; i++)
        {
            await agents[0].TakeAsync("G-1");
            await agents[0].CallAsync("release_work_item", new { key = "G-1", reason = "Restarting", stopping = true });
        }
        for (var i = 0; i < 3; i++)
        {
            await agents[i % 2].TakeAsync("G-1");
            var given = await agents[i % 2].CallAsync("release_work_item", new { key = "G-1", reason = "There is no access to the mail server." });
            Assert.Equal(i == 2, given.GetProperty("note").ValueKind == JsonValueKind.String);
        }
        var claim = await agents[0].ClaimAsync();
        Assert.False(claim.GetProperty("claimed").GetBoolean());
        Assert.Equal(["G-1"], Texts(claim, "needsAttention"));
        var waiting = (await project.WorkAsync(owner, "G-1")).Claim!;
        Assert.Equal(("NeedsAttention", 3), (waiting.State, waiting.GiveBackCount));

        Assert.Equal(HttpStatusCode.OK, await project.DecideAsync(owner, "G-1", "release", "The access is there now."));
        var again = await agents[1].TakeAsync("G-1");
        Assert.Equal("Agents gave this work back several times, and a person wants you to try again: \"The access is there now.\"",
            Texts(again.GetProperty("bundle"), "warnings")[0]);
        // There is nothing to offer again now.
        Assert.Equal(0, (await project.WorkAsync(owner, "G-1")).Claim!.GiveBackCount);
    }

    [Fact]
    public async Task Two_sessions_with_one_key_do_not_end_each_others_jobs()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        var agent = await _server.ExecutionAgentAsync(project);
        await project.CreateWorkAsync(owner, "Z-1");
        await project.CreateWorkAsync(owner, "Z-2");

        var one = (await agent.TakeAsync("Z-1")).GetProperty("claimId").GetGuid();
        // With one job there is no doubt which one is meant.
        await agent.CallAsync("heartbeat_work_item", new { key = "Z-1", note = "Session one" });
        var second = await agent.TakeAsync("Z-2");
        var two = second.GetProperty("claimId").GetGuid();
        Assert.Contains("You already hold Z-1", second.GetProperty("hint").GetString());

        Assert.StartsWith("-32602 Your key holds 2 jobs (Z-1, Z-2)", await agent.RefusedAsync("release_work_item", new { key = "Z-1", reason = "Not mine?" }));
        Assert.StartsWith("-32009 That claim on Z-1 has ended", await agent.RefusedAsync("release_work_item", new { key = "Z-1", reason = "Not mine?", claimId = two }));
        await agent.CallAsync("heartbeat_work_item", new { key = "Z-1", note = "Session one", claimId = one });
        await agent.CallAsync("report_work_item", new { key = "Z-2", state = "Completed", reason = "Session two", claimId = two });
        await agent.CallAsync("release_work_item", new { key = "Z-1", reason = "Only one job is left", stopping = true });

        // Whoever takes the work again has another claim, also with the same key.
        var three = (await agent.TakeAsync("Z-1")).GetProperty("claimId").GetGuid();
        Assert.NotEqual(one, three);
        Assert.StartsWith("-32009 That claim on Z-1 has ended", await agent.RefusedAsync("report_work_item", new { key = "Z-1", state = "Completed", reason = "Late", claimId = one }));
        var other = await _server.ExecutionAgentAsync(project);
        JsonElement Item(JsonElement list) => list.GetProperty("workItems").EnumerateArray().Single(entry => entry.GetProperty("key").GetString() == "Z-1");
        Assert.Equal(three, Item(await agent.CallAsync("list_work_items", new { })).GetProperty("claimId").GetGuid());
        Assert.Equal(JsonValueKind.Null, Item(await other.CallAsync("list_work_items", new { })).GetProperty("claimId").ValueKind);
    }

    [Fact]
    public async Task An_agent_cannot_touch_another_agents_session_and_leaves_decisions_to_people()
    {
        var project = await _server.ProjectAsync();
        using var owner = _server.Person(project, project.Owner);
        using var member = _server.Person(project, project.Member);
        var (one, two) = (await _server.ExecutionAgentAsync(project), await _server.ExecutionAgentAsync(project));
        var outsider = await _server.ExecutionAgentAsync(await _server.SiblingAsync(project));
        var (session, other) = (await one.RegisterAsync(), await two.RegisterAsync());
        string Revoke(Guid runtime) => $"{project.Route}/coordination/runtimes/{runtime}/revoke";

        Assert.Equal(HttpStatusCode.NotFound, (await two.Client.PostAsync(Revoke(session), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Client.PostAsync(Revoke(session), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.PostAsync(Revoke(session), null)).StatusCode);
        foreach (var read in new[] { "runtimes", "campaigns", "channels" })
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.Client.GetAsync($"{project.Route}/coordination/{read}")).StatusCode);

        // The number of a session is no secret, so it does not help without the key that belongs to it.
        var lease = TaskLease.Acquire(project.Tenant.Id, project.Project.Id, WorkPackageId.New(), new RuntimeId(session), "src/orders", 7, TimeSpan.FromHours(1));
        await _server.InDatabaseAsync(async db =>
        {
            db.TaskLeases.Add(lease);
            await db.SaveChangesAsync();
        });
        Assert.StartsWith("-32004 You have no runtime", await two.RefusedAsync("release_lease", new { leaseId = lease.Id.Value, expectedFence = 7 }, session));
        var channel = (await one.CallAsync("open_channel", new { channelType = "project" })).GetProperty("id").GetGuid();
        object Message(string key) => new { channelId = channel, messageType = "note", payload = new { text = "Hello" }, idempotencyKey = key };
        Assert.StartsWith("-32004 You have no runtime", await two.RefusedAsync("send_project_message", Message("a"), session));
        await one.CallAsync("send_project_message", Message("a"), session);
        await one.CallAsync("release_lease", new { leaseId = lease.Id.Value, expectedFence = 7 }, session);

        // An agent registers itself, whoever it names, and may end its own session. An Owner may end any.
        using var pretending = await two.Client.PostAsJsonAsync($"{project.Route}/coordination/runtimes",
            new { agentPrincipalId = one.Principal.Id.Value, runtimeClass = "desktop", protocolVersion = "1", capabilities = Array.Empty<string>(), attestationRef = Guid.NewGuid().ToString("N") });
        var registered = (await pretending.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await _server.InDatabaseAsync(async db => Assert.Equal(two.Principal.Id, (await db.AgentRuntimeInstances.SingleAsync(row => row.Id == new RuntimeId(registered))).PrincipalId));
        Assert.Equal(HttpStatusCode.NoContent, (await two.Client.PostAsync(Revoke(other), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync(Revoke(session), null)).StatusCode);

        foreach (var decision in new[] { "integration-queue", "offers" })
            Assert.Equal(HttpStatusCode.Forbidden, (await one.Client.PostAsJsonAsync($"{project.Route}/coordination/{decision}/{Guid.NewGuid()}/decide", new { accept = true, expectedFence = 0 })).StatusCode);
    }

    [Fact]
    public async Task No_message_is_lost_when_agents_use_the_same_key_or_send_at_once()
    {
        var project = await _server.ProjectAsync();
        var (one, two) = (await _server.ExecutionAgentAsync(project), await _server.ExecutionAgentAsync(project));
        var channel = (await one.CallAsync("open_channel", new { channelType = "project" })).GetProperty("id").GetGuid();
        Task<JsonElement> Say(TestAgent agent, string text, string key) =>
            agent.CallAsync("send_project_message", new { channelId = channel, messageType = "note", payload = new { text }, idempotencyKey = key });

        var first = (await Say(one, "From one", "status-1")).GetProperty("id").GetGuid();
        Assert.NotEqual(first, (await Say(two, "From two", "status-1")).GetProperty("id").GetGuid());
        Assert.Equal(first, (await Say(one, "From one", "status-1")).GetProperty("id").GetGuid()); // Sent again after a lost answer.

        await Task.WhenAll(Enumerable.Range(0, 24).Select(number => Say(number % 2 == 0 ? one : two, $"{number}", $"burst-{number}")));
        await _server.InDatabaseAsync(async db =>
        {
            var numbers = await db.CoordinationMessages.Where(message => message.ChannelId == new ChannelId(channel)).Select(message => message.Sequence).OrderBy(number => number).ToListAsync();
            Assert.Equal(Enumerable.Range(1, 26).Select(number => (long)number), numbers);
        });
    }
}
