using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Proves the API host boots in-process and the probe surface responds. This is the harness every
/// later module-level integration test builds on.
/// </summary>
public sealed class HealthEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthEndpointTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Liveness_endpoint_reports_healthy()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_endpoint_reports_database_connectivity()
    {
        using var factory = new IdentityTestFactory();
        factory.PrepareDatabase();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("ready", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Version_endpoint_reports_the_build_to_signed_in_callers_only()
    {
        using var factory = new IdentityTestFactory();
        factory.PrepareDatabase();

        using var signedIn = factory.CreateAuthenticatedHumanClient(Guid.NewGuid(), Guid.NewGuid());
        using var response = await signedIn.GetAsync(new Uri("/version", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("devweave-api", doc.RootElement.GetProperty("service").GetString());
        // The DevWeave build version (docs/version-policy.md), the same the MCP server reports.
        Assert.Equal(DevWeave.Application.Versioning.DevWeaveBuild.Version, doc.RootElement.GetProperty("version").GetString());
        Assert.True(doc.RootElement.TryGetProperty("startedAt", out _));

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/version");
        anonymous.Headers.Add("X-Test-Anonymous", "true");
        using var denied = await factory.CreateClient().SendAsync(anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task Root_endpoint_identifies_the_product()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("DevWeave", body, StringComparison.Ordinal);
    }
}
