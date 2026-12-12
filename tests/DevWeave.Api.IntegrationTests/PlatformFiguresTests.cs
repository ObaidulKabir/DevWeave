using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DevWeave.Api.IntegrationTests;

/// <summary>The platform watches every tenant in names and numbers, and only its named people get in (ADR-006).</summary>
public sealed class PlatformFiguresTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;

    public PlatformFiguresTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
    }

    [Fact]
    public async Task It_counts_what_shows_whether_a_project_is_working_and_nothing_a_tenant_wrote()
    {
        Tenant tenant;
        Principal owner;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            tenant = Tenant.Create($"Sweet {Guid.NewGuid():N}");
            owner = Principal.Create(tenant.Id, $"owner-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
            var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
            var project = Project.Create(tenant.Id, "Cake shop", Guid.NewGuid().ToString("N"), "A secret description", profile.Id, owner.Id);
            var membership = Membership.Invite(tenant.Id, owner.Id, MembershipRole.Owner);
            membership.Activate();
            WorkItem Item(string key) => WorkItem.Create(tenant.Id, project.Id, key, $"Secret title {key}", "Secret text", null, null, null, WorkPriority.Normal, owner.Id);
            db.AddRange(tenant, owner, profile, project, membership, Item("W-1"), Item("W-2"));
            await db.SaveChangesAsync();
        }

        using var server = _factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:Oidc:Authority"] = "https://sign-in.example.test" })));
        using var platform = Client(server, tenant.Id.Value, owner.Id.Value, named: true);
        Assert.True((await platform.GetFromJsonAsync<JsonElement>("/platform/access")).GetProperty("dashboard").GetBoolean());
        var text = await platform.GetStringAsync("/platform/figures");
        Assert.DoesNotContain("Secret", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@example.test", text, StringComparison.Ordinal);
        var figures = JsonDocument.Parse(text).RootElement;
        var seen = figures.GetProperty("tenants").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == tenant.Id.Value);
        Assert.Equal((tenant.Name, 1, 1), (seen.GetProperty("name").GetString(), seen.GetProperty("members").GetInt32(), seen.GetProperty("projects").GetInt32()));
        var one = figures.GetProperty("projects").EnumerateArray().Single(row => row.GetProperty("tenantId").GetGuid() == tenant.Id.Value);
        Assert.Equal(("Cake shop", false, 2, 0), (one.GetProperty("name").GetString(), one.GetProperty("planLocked").GetBoolean(),
            one.GetProperty("openWork").GetInt32(), one.GetProperty("stuckWork").GetInt32()));

        // The same person's ordinary token is not enough for somebody the settings do not name.
        using var stranger = Client(server, tenant.Id.Value, Guid.NewGuid(), named: false);
        Assert.False((await stranger.GetAsync("/platform/figures")).IsSuccessStatusCode);
        Assert.False((await stranger.GetAsync("/platform/access")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task It_is_off_unless_people_sign_in_through_an_identity_provider()
    {
        using var client = _factory.CreatePlatformAdminClient(Guid.NewGuid(), Guid.NewGuid());
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/platform/access")).GetProperty("dashboard").GetBoolean());
        using var figures = await client.GetAsync("/platform/figures");
        Assert.Equal(HttpStatusCode.NotFound, figures.StatusCode);
    }

    private static HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> server, Guid tenantId, Guid principalId, bool named)
    {
        var client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", IdentityTestFactory.IssueTestOidcToken(tenantId, principalId, isPlatformAdmin: named));
        return client;
    }
}
