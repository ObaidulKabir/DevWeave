using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Lifecycle.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// The server with the rights it has in production: it reaches the database as the limited role, so a missing right or a row that
/// another workspace could read shows up, and it checks memberships on every route.
/// </summary>
internal sealed class LimitedServer : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly IdentityTestFactory _factory;
    private readonly WebApplicationFactory<Program> _server;

    public LimitedServer(IdentityTestFactory factory)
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

    /// <summary>Somebody without any key, such as GitHub. Without the header the test setup signs callers in as a made-up person.</summary>
    public HttpClient Anybody()
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Anonymous", "true");
        return client;
    }

    public HttpClient Person(TestProject project, Principal person)
    {
        var client = _server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IdentityTestFactory.IssueTestOidcToken(project.Tenant.Id.Value, person.Id.Value));
        return client;
    }

    public HttpClient Agent(TestProject project, Principal agent)
    {
        var client = _server.CreateClient();
        var token = _server.Services.GetRequiredService<IAccessTokenService>().Issue(project.Tenant.Id, agent.Id, PrincipalType.AiAgent, TimeSpan.FromHours(1));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Looks at the database, or changes it, with every right.</summary>
    public async Task InDatabaseAsync(Func<DevWeaveDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>());
    }

    /// <summary>A workspace with an owner, a member and a project.</summary>
    public async Task<TestProject> ProjectAsync()
    {
        var tenant = Tenant.Create($"Trial {Guid.NewGuid():N}");
        var owner = Principal.Create(tenant.Id, $"owner-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var member = Principal.Create(tenant.Id, $"member-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
        var project = Project.Create(tenant.Id, "Shop", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        Membership Join(Principal person, MembershipRole role)
        {
            var membership = Membership.Invite(tenant.Id, person.Id, role);
            membership.Activate();
            return membership;
        }
        await InDatabaseAsync(async db =>
        {
            db.AddRange(tenant, owner, member, profile, project, Join(owner, MembershipRole.Owner), Join(member, MembershipRole.Member),
                ProjectMembership.Grant(tenant.Id, project.Id, owner.Id, ProjectRole.Owner),
                ProjectMembership.Grant(tenant.Id, project.Id, member.Id, ProjectRole.Member));
            await db.SaveChangesAsync();
        });
        return new TestProject(tenant, project, owner, member);
    }

    /// <summary>Another project of the same workspace.</summary>
    public async Task<TestProject> SiblingAsync(TestProject project)
    {
        var sibling = Project.Create(project.Tenant.Id, "Another", Guid.NewGuid().ToString("N"), null, project.Project.LifecycleProfileId, project.Owner.Id);
        await InDatabaseAsync(async db =>
        {
            db.AddRange(sibling, ProjectMembership.Grant(project.Tenant.Id, sibling.Id, project.Owner.Id, ProjectRole.Owner));
            await db.SaveChangesAsync();
        });
        return project with { Project = sibling };
    }

    public Task<TestAgent> ExecutionAgentAsync(TestProject project) => AgentAsync(project, AgentCapability.ReadKnowledge, AgentCapability.ExecuteWorkflow);
    public Task<TestAgent> CombinedAgentAsync(TestProject project) =>
        AgentAsync(project, AgentCapability.ReadKnowledge, AgentCapability.ExecuteWorkflow, AgentCapability.WriteKnowledge);

    private async Task<TestAgent> AgentAsync(TestProject project, params AgentCapability[] capabilities)
    {
        var agent = Principal.Create(project.Tenant.Id, $"agent-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
        await InDatabaseAsync(async db =>
        {
            db.AddRange(agent, ProjectMembership.Grant(project.Tenant.Id, project.Project.Id, agent.Id, ProjectRole.Member),
                AgentCredential.Issue(project.Tenant.Id, agent.Id, "test", "hashed-test-secret", null));
            foreach (var capability in capabilities)
            {
                var grant = AgentGrant.Propose(project.Tenant.Id, project.Project.Id, agent.Id, capability, null, Classification.Internal);
                grant.Approve(project.Owner.Id);
                db.Add(grant);
            }
            await db.SaveChangesAsync();
        });
        return new TestAgent(Agent(project, agent), agent, project);
    }
}

internal sealed record TestProject(Tenant Tenant, Project Project, Principal Owner, Principal Member)
{
    public string Route => $"/tenants/{Tenant.Id.Value}/projects/{Project.Id.Value}";
    public string Repositories => $"{Route}/repositories";

    public async Task<WorkItemResponse> CreateWorkAsync(HttpClient person, string key, params Guid[] dependsOn)
    {
        using var response = await person.PostAsJsonAsync($"{Route}/work-items",
            new CreateWorkItemRequest(key, $"Build {key}", "", null, null, null, WorkPriority.Normal, dependsOn), LimitedServer.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WorkItemResponse>(LimitedServer.Json))!;
    }

    public async Task<WorkItemResponse> WorkAsync(HttpClient person, string key) =>
        (await person.GetFromJsonAsync<WorkItemResponse[]>($"{Route}/work-items", LimitedServer.Json))!.Single(item => item.Key == key);

    /// <summary>What a person does on the Work page. Returns the answer's status.</summary>
    public async Task<HttpStatusCode> DecideAsync(HttpClient person, string key, string action, string reason, PlannedWorkState? planned = null)
    {
        var item = await WorkAsync(person, key);
        using var request = new HttpRequestMessage(planned is null ? HttpMethod.Post : HttpMethod.Patch, $"{Route}/work-items/{item.Id}/{action}")
        {
            Content = planned is { } state
                ? JsonContent.Create(new UpdatePlannedStateRequest(state, reason, item.Version), options: LimitedServer.Json)
                : JsonContent.Create(new ReviewWorkRequest(reason, item.Version), options: LimitedServer.Json),
        };
        using var response = await person.SendAsync(request);
        return response.StatusCode;
    }

    public Task<HttpStatusCode> CancelAsync(HttpClient person, string key, string reason) => DecideAsync(person, key, "planned-state", reason, PlannedWorkState.Cancelled);
}

internal sealed record TestAgent(HttpClient Client, Principal Principal, TestProject Project)
{
    private async Task<JsonElement> SendAsync(string name, object arguments, Guid? runtime)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Project.Route}/mcp/rpc")
        {
            Content = JsonContent.Create(new JsonRpcRequest("2.0", 1, McpMethods.CallTool, new { name, arguments })),
        };
        if (runtime is { } id)
            request.Headers.Add("X-Runtime-Id", id.ToString());
        using var response = await Client.SendAsync(request);
        using var envelope = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        return envelope.RootElement.Clone();
    }

    public async Task<JsonElement> CallAsync(string name, object arguments, Guid? runtime = null) => McpJson.Payload(await SendAsync(name, arguments, runtime));

    /// <summary>The words an agent gets when it is refused, with the kind of refusal in front.</summary>
    public async Task<string> RefusedAsync(string name, object arguments, Guid? runtime = null)
    {
        var envelope = await SendAsync(name, arguments, runtime);
        Assert.True(envelope.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object, $"{name} was not refused: {envelope}");
        return $"{error.GetProperty("code").GetInt32()} {error.GetProperty("message").GetString()}";
    }

    public Task<JsonElement> ClaimAsync() => CallAsync("claim_next_ready_work_item", new { estimateMinMinutes = 5, estimateMaxMinutes = 30 });

    /// <summary>Takes the next job and makes sure it is the expected one. Returns the whole answer.</summary>
    public async Task<JsonElement> TakeAsync(string key)
    {
        var claim = await ClaimAsync();
        Assert.True(claim.GetProperty("claimed").GetBoolean(), claim.ToString());
        Assert.Equal(key, claim.GetProperty("workItem").GetProperty("key").GetString());
        return claim;
    }

    public Task<JsonElement> ReportAsync(string key, string state, string reason) => CallAsync("report_work_item", new { key, state, reason });

    public async Task<Guid> RegisterAsync() =>
        (await CallAsync("register_runtime", new { runtimeClass = "desktop", protocolVersion = "1", attestationRef = Guid.NewGuid().ToString("N") })).GetProperty("id").GetGuid();
}
