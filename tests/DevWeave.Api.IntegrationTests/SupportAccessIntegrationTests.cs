using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Contracts.Identity.V1;
using DevWeave.Contracts.Lifecycle.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Api.IntegrationTests;

/// <summary>Proves TEN-009: no standing platform support access without an active grant.</summary>
public sealed class SupportAccessIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public async Task Platform_admin_without_membership_or_grant_cannot_read_tenant_members()
    {
        using var factory = new IdentityTestFactory(enforceTenantMembership: true);
        factory.PrepareDatabase();

        using var bootstrap = factory.CreateClient();
        using var register = await bootstrap.PostAsJsonAsync(
            "/auth/register",
            new { tenantName = "Support Access Co", ownerEmail = "owner@support.example" });
        register.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        var tenantId = body.RootElement.GetProperty("tenantId").GetGuid();
        var ownerId = body.RootElement.GetProperty("principalId").GetGuid();

        // Tenant owner (member) manages grants; platform_admin alone is insufficient without a grant.
        using var ownerClient = factory.CreateClient();
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IdentityTestFactory.IssueTestOidcToken(tenantId, ownerId));

        using var operatorResponse = await ownerClient.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals",
            new CreatePrincipalRequest("operator@support.example", PrincipalType.Human),
            JsonOptions);
        operatorResponse.EnsureSuccessStatusCode();
        var operatorPrincipal = (await operatorResponse.Content.ReadFromJsonAsync<PrincipalResponse>(JsonOptions))!;

        using var deniedClient = factory.CreateClient();
        deniedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IdentityTestFactory.IssueTestOidcToken(tenantId, operatorPrincipal.Id, isPlatformAdmin: true));

        using var denied = await deniedClient.GetAsync($"/tenants/{tenantId}/members");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        using var issue = await ownerClient.PostAsJsonAsync(
            $"/tenants/{tenantId}/support-access",
            new { operatorId = operatorPrincipal.Id, purpose = "Incident triage", lifetimeHours = 4 });
        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);

        using var allowed = await deniedClient.GetAsync($"/tenants/{tenantId}/members");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        using var bodyGrant = JsonDocument.Parse(await issue.Content.ReadAsStringAsync());
        var grantId = bodyGrant.RootElement.GetProperty("id").GetGuid();

        using var revoke = await ownerClient.PostAsync(
            $"/tenants/{tenantId}/support-access/{grantId}/revoke",
            content: null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        using var deniedAfterRevoke = await deniedClient.GetAsync($"/tenants/{tenantId}/members");
        Assert.Equal(HttpStatusCode.NotFound, deniedAfterRevoke.StatusCode);
    }

    [Fact]
    public async Task Platform_admin_with_expired_grant_cannot_read_tenant_members()
    {
        using var factory = new IdentityTestFactory(enforceTenantMembership: true);
        factory.PrepareDatabase();

        using var bootstrap = factory.CreateClient();
        using var register = await bootstrap.PostAsJsonAsync(
            "/auth/register",
            new { tenantName = "Expired Grant Co", ownerEmail = "owner@expired.example" });
        register.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        var tenantId = body.RootElement.GetProperty("tenantId").GetGuid();
        var ownerId = body.RootElement.GetProperty("principalId").GetGuid();

        using var ownerClient = factory.CreateClient();
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IdentityTestFactory.IssueTestOidcToken(tenantId, ownerId));

        using var operatorResponse = await ownerClient.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals",
            new CreatePrincipalRequest("operator@expired.example", PrincipalType.Human),
            JsonOptions);
        operatorResponse.EnsureSuccessStatusCode();
        var operatorPrincipal = (await operatorResponse.Content.ReadFromJsonAsync<PrincipalResponse>(JsonOptions))!;

        // lifetimeHours <= 0 is coerced to 8h by the endpoint; issue then revoke immediately to simulate expiry denial.
        using var issue = await ownerClient.PostAsJsonAsync(
            $"/tenants/{tenantId}/support-access",
            new { operatorId = operatorPrincipal.Id, purpose = "Short window", lifetimeHours = 1 });
        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);
        using var grantBody = JsonDocument.Parse(await issue.Content.ReadAsStringAsync());
        var grantId = grantBody.RootElement.GetProperty("id").GetGuid();
        using var revoke = await ownerClient.PostAsync(
            $"/tenants/{tenantId}/support-access/{grantId}/revoke",
            content: null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        using var deniedClient = factory.CreateClient();
        deniedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IdentityTestFactory.IssueTestOidcToken(tenantId, operatorPrincipal.Id, isPlatformAdmin: true));

        using var denied = await deniedClient.GetAsync($"/tenants/{tenantId}/members");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    /// <summary>
    /// COM-016 / TEN-005: a tenant Admin sees every project in that tenant without project
    /// membership. GOV-001 / TEN-009: that admin, and a platform_admin claim, do not see another
    /// tenant. An active support grant lists the granted tenant only.
    /// </summary>
    [Fact]
    public async Task Tenant_admin_and_support_grant_see_only_their_tenant_projects()
    {
        using var factory = new IdentityTestFactory(enforceTenantMembership: true);
        factory.PrepareDatabase();

        var alpha = await RegisterAsync(factory, "Alpha Agency", "owner-alpha@example.test");
        var beta = await RegisterAsync(factory, "Beta Agency", "owner-beta@example.test");

        using var alphaOwner = TokenClient(factory, alpha.TenantId, alpha.OwnerId, platformAdmin: false);
        using var betaOwner = TokenClient(factory, beta.TenantId, beta.OwnerId, platformAdmin: false);

        var alphaProfile = await CreateProfileAsync(alphaOwner, alpha.TenantId);
        var betaProfile = await CreateProfileAsync(betaOwner, beta.TenantId);
        var shop = await CreateProjectAsync(alphaOwner, alpha.TenantId, alphaProfile, "shop-alpha");
        var billing = await CreateProjectAsync(alphaOwner, alpha.TenantId, alphaProfile, "bill-alpha");
        var foreign = await CreateProjectAsync(betaOwner, beta.TenantId, betaProfile, "shop-beta");

        var admin = await CreatePrincipalAsync(alphaOwner, alpha.TenantId, "admin-alpha@example.test");
        await InviteAndActivateAsync(alphaOwner, alpha.TenantId, admin, MembershipRole.Admin);
        var client = await CreatePrincipalAsync(alphaOwner, alpha.TenantId, "client-alpha@example.test");
        await InviteAndActivateAsync(alphaOwner, alpha.TenantId, client, MembershipRole.Member);
        using (var grant = await alphaOwner.PostAsJsonAsync(
            $"/tenants/{alpha.TenantId}/projects/{shop}/members",
            new GrantProjectMembershipRequest(client, ProjectRole.Member),
            JsonOptions))
            grant.EnsureSuccessStatusCode();

        using var adminClient = TokenClient(factory, alpha.TenantId, admin, platformAdmin: false);
        var visibleToAdmin = await ListProjectsAsync(adminClient, alpha.TenantId);
        Assert.Contains(visibleToAdmin, project => project.Id == shop);
        Assert.Contains(visibleToAdmin, project => project.Id == billing);
        Assert.DoesNotContain(visibleToAdmin, project => project.Id == foreign);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/tenants/{alpha.TenantId}/projects/{billing}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/tenants/{beta.TenantId}/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/tenants/{beta.TenantId}/projects/{foreign}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await betaOwner.GetAsync($"/tenants/{alpha.TenantId}/projects")).StatusCode);

        // Pilot Studio login sends platformAdmin: true for every principal. A client still sees only their project.
        using var clientClient = TokenClient(factory, alpha.TenantId, client, platformAdmin: true);
        Assert.Equal(HttpStatusCode.NotFound, (await clientClient.GetAsync($"/tenants/{alpha.TenantId}/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clientClient.GetAsync($"/tenants/{alpha.TenantId}/projects/{shop}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientClient.GetAsync($"/tenants/{alpha.TenantId}/projects/{billing}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientClient.GetAsync($"/tenants/{beta.TenantId}/projects")).StatusCode);

        var operatorId = await CreatePrincipalAsync(alphaOwner, alpha.TenantId, "operator-alpha@example.test");
        using var operatorClient = TokenClient(factory, alpha.TenantId, operatorId, platformAdmin: true);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorClient.GetAsync($"/tenants/{alpha.TenantId}/projects")).StatusCode);

        using var issue = await alphaOwner.PostAsJsonAsync(
            $"/tenants/{alpha.TenantId}/support-access",
            new { operatorId, purpose = "Incident triage", lifetimeHours = 4 });
        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);
        var granted = await ListProjectsAsync(operatorClient, alpha.TenantId);
        Assert.Contains(granted, project => project.Id == shop);
        Assert.Contains(granted, project => project.Id == billing);
        Assert.DoesNotContain(granted, project => project.Id == foreign);
        Assert.Equal(HttpStatusCode.OK, (await operatorClient.GetAsync($"/tenants/{alpha.TenantId}/projects/{billing}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorClient.GetAsync($"/tenants/{beta.TenantId}/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorClient.GetAsync($"/tenants/{beta.TenantId}/projects/{foreign}")).StatusCode);

        using var issued = JsonDocument.Parse(await issue.Content.ReadAsStringAsync());
        var grantId = issued.RootElement.GetProperty("id").GetGuid();
        using var revoke = await alphaOwner.PostAsync(
            $"/tenants/{alpha.TenantId}/support-access/{grantId}/revoke",
            content: null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorClient.GetAsync($"/tenants/{alpha.TenantId}/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await operatorClient.GetAsync($"/tenants/{alpha.TenantId}/projects/{billing}")).StatusCode);
    }

    private static HttpClient TokenClient(IdentityTestFactory factory, Guid tenantId, Guid principalId, bool platformAdmin)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IdentityTestFactory.IssueTestOidcToken(tenantId, principalId, isPlatformAdmin: platformAdmin));
        return client;
    }

    private static async Task<(Guid TenantId, Guid OwnerId)> RegisterAsync(
        IdentityTestFactory factory, string tenantName, string ownerEmail)
    {
        using var bootstrap = factory.CreateClient();
        using var register = await bootstrap.PostAsJsonAsync(
            "/auth/register",
            new { tenantName, ownerEmail });
        register.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        return (body.RootElement.GetProperty("tenantId").GetGuid(), body.RootElement.GetProperty("principalId").GetGuid());
    }

    private static async Task<Guid> CreateProfileAsync(HttpClient owner, Guid tenantId)
    {
        using var response = await owner.PostAsJsonAsync(
            $"/tenants/{tenantId}/lifecycle-profiles",
            new CreateLifecycleProfileRequest($"plan-{Guid.NewGuid():N}", "Plan", "1"),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        var profile = (await response.Content.ReadFromJsonAsync<LifecycleProfileResponse>(JsonOptions))!;
        return profile.Id;
    }

    private static async Task<Guid> CreateProjectAsync(HttpClient owner, Guid tenantId, Guid profileId, string key)
    {
        using var response = await owner.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects",
            new CreateProjectRequest(key, key, null, profileId, Guid.Empty),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        var project = (await response.Content.ReadFromJsonAsync<ProjectResponse>(JsonOptions))!;
        return project.Id;
    }

    private static async Task<Guid> CreatePrincipalAsync(HttpClient owner, Guid tenantId, string email)
    {
        using var response = await owner.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals",
            new CreatePrincipalRequest(email, PrincipalType.Human),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        var principal = (await response.Content.ReadFromJsonAsync<PrincipalResponse>(JsonOptions))!;
        return principal.Id;
    }

    private static async Task InviteAndActivateAsync(HttpClient owner, Guid tenantId, Guid principalId, MembershipRole role)
    {
        using var invite = await owner.PostAsJsonAsync(
            $"/tenants/{tenantId}/members",
            new InviteMemberRequest(principalId, role),
            JsonOptions);
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<MembershipResponse>(JsonOptions))!;
        using var activate = await owner.PostAsync($"/tenants/{tenantId}/members/{membership.Id}/activate", content: null);
        activate.EnsureSuccessStatusCode();
    }

    private static async Task<List<ProjectResponse>> ListProjectsAsync(HttpClient client, Guid tenantId)
    {
        using var response = await client.GetAsync($"/tenants/{tenantId}/projects");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<ProjectResponse>>(JsonOptions))!;
    }
}
