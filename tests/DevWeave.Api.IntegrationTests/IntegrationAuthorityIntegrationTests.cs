using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Identity.V1;
using DevWeave.Contracts.Lifecycle.V1;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Source-control phase 1, slice 1. Only people advance merge state (DEVW-ARCH-001 §5.2): an agent may queue an
/// integration but never decide one. And the tenant integration registry (INT-001, INT-008) is changed only by a
/// tenant Owner or Admin.
/// </summary>
public sealed class IntegrationAuthorityIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    private readonly IdentityTestFactory _factory;
    private readonly HttpClient _anon;

    public IntegrationAuthorityIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
        _anon = _factory.CreateClient();
    }

    [Fact]
    public async Task An_agent_cannot_decide_an_integration_but_a_person_reaches_the_decision()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = await CreateTenantAsync($"Decide {suffix}");
        var owner = await CreatePrincipalAsync(tenant.Id, $"owner-{suffix}@decide.test", PrincipalType.Human, MembershipRole.Owner);
        var profile = await CreateLifecycleProfileAsync(tenant.Id);
        var project = await CreateProjectAsync(tenant.Id, $"shop-{suffix}", profile.Id, owner.Id);
        var agent = await CreatePrincipalAsync(tenant.Id, $"agent-{suffix}@decide.test", PrincipalType.AiAgent, MembershipRole.Member);
        await GrantExecuteWorkflowAsync(tenant.Id, project.Id, agent.Id, owner.Id);

        var decide = $"/tenants/{tenant.Id}/projects/{project.Id}/coordination/integration-queue/{Guid.NewGuid()}/decide";

        // Even with ExecuteWorkflow on the project, the agent is refused before the queue item is looked up.
        var agentClient = _factory.CreateAuthenticatedAgentClient(tenant.Id, agent.Id);
        using var refused = await agentClient.PostAsJsonAsync(decide, new { expectedFence = 1L }, Json);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        // A person passes the check and gets the decision's own answer: there is no such queue item.
        var person = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id);
        using var reached = await person.PostAsJsonAsync(decide, new { expectedFence = 1L }, Json);
        Assert.Equal(HttpStatusCode.NotFound, reached.StatusCode);
    }

    [Fact]
    public async Task Only_a_tenant_owner_or_admin_changes_the_integration_registry()
    {
        // The default test factory switches the tenant membership middleware off; this rule lives there.
        using var strict = new IdentityTestFactory(enforceTenantMembership: true);
        strict.PrepareDatabase();
        using var bootstrap = strict.CreateClient();
        using var tenantResponse = await bootstrap.PostAsJsonAsync(
            "/tenants", new CreateTenantRequest($"Registry {Guid.NewGuid():N}"), Json);
        tenantResponse.EnsureSuccessStatusCode();
        var tenant = (await tenantResponse.Content.ReadFromJsonAsync<TenantResponse>(Json))!;

        var owner = await SeedMemberAsync(strict, tenant.Id, "owner", MembershipRole.Owner);
        var admin = await SeedMemberAsync(strict, tenant.Id, "admin", MembershipRole.Admin);
        var member = await SeedMemberAsync(strict, tenant.Id, "member", MembershipRole.Member);
        var draft = new IntegrationDraft("github", "project:shop", "secret-ref-1", new[] { "pull_request.number" });

        using var memberClient = strict.CreateAuthenticatedHumanClient(tenant.Id, member);
        using (var refused = await memberClient.PostAsJsonAsync($"/tenants/{tenant.Id}/integrations", draft, Json))
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);

        using var ownerClient = strict.CreateAuthenticatedHumanClient(tenant.Id, owner);
        using var connected = await ownerClient.PostAsJsonAsync($"/tenants/{tenant.Id}/integrations", draft, Json);
        Assert.Equal(HttpStatusCode.Accepted, connected.StatusCode);
        var integrationId = (await connected.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
        var integration = $"/tenants/{tenant.Id}/integrations/{integrationId}";

        // A Member can neither rotate nor disconnect what an Owner connected, nor push events through it.
        using (var rotate = await memberClient.PostAsJsonAsync($"{integration}/rotate", "stolen-ref", Json))
            Assert.Equal(HttpStatusCode.NotFound, rotate.StatusCode);
        using (var disconnect = await memberClient.DeleteAsync(integration))
            Assert.Equal(HttpStatusCode.NotFound, disconnect.StatusCode);
        using (var ingress = await memberClient.PostAsJsonAsync($"{integration}/events",
                   new IngressEnvelope("evt-member", DateTimeOffset.UtcNow, "1.0", "{}"), Json))
            Assert.Equal(HttpStatusCode.NotFound, ingress.StatusCode);

        // An Admin can.
        using var adminClient = strict.CreateAuthenticatedHumanClient(tenant.Id, admin);
        using (var rotate = await adminClient.PostAsJsonAsync($"{integration}/rotate", "secret-ref-2", Json))
            Assert.Equal(HttpStatusCode.NoContent, rotate.StatusCode);
        using (var disconnect = await adminClient.DeleteAsync(integration))
            Assert.Equal(HttpStatusCode.NoContent, disconnect.StatusCode);
    }

    private static async Task<Guid> SeedMemberAsync(IdentityTestFactory factory, Guid tenantId, string name, MembershipRole role)
    {
        var tenant = new TenantId(tenantId);
        var principal = Principal.Create(tenant, $"{name}-{Guid.NewGuid():N}@registry.test", PrincipalType.Human);
        var membership = Membership.Invite(tenant, principal.Id, role);
        membership.Activate();
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().TenantId = tenantId;
        await scope.ServiceProvider.GetRequiredService<IPrincipalRepository>().AddAsync(principal);
        await scope.ServiceProvider.GetRequiredService<IMembershipRepository>().AddAsync(membership);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        return principal.Id.Value;
    }

    private sealed record IdResponse(Guid Id);

    private async Task GrantExecuteWorkflowAsync(Guid tenantId, Guid projectId, Guid agentId, Guid ownerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var grant = AgentGrant.Propose(new TenantId(tenantId), new ProjectId(projectId), new PrincipalId(agentId),
            AgentCapability.ExecuteWorkflow, null, Classification.Internal);
        grant.Approve(new PrincipalId(ownerId));
        db.Add(grant);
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
            new CreateLifecycleProfileRequest("authority", "Authority", "1.0"), Json);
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
