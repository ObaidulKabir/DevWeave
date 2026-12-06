using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// A request the API cannot read is the caller's mistake: it gets a 4xx that names the field, never a 500. ASP.NET
/// behaves differently by environment (Development throws, others answer with an empty 400), so both are covered.
/// </summary>
public sealed class BadRequestBodyTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;

    public BadRequestBodyTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
    }

    private const string Json = "application/json";

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task A_value_of_the_wrong_type_is_a_400_that_names_the_field(string environment)
    {
        var (status, error, field) = await PostRevisionAsync(environment,
            """{"expectedCurrentRevisionNumber":null,"schemaVersion":"1.0","content":"{}","reason":"x"}""", Json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("expectedCurrentRevisionNumber", field);
        Assert.Contains("expectedCurrentRevisionNumber", error, StringComparison.Ordinal);
        // Nothing about the server's own types reaches the caller.
        Assert.DoesNotContain("DevWeave.", error, StringComparison.Ordinal);
        Assert.DoesNotContain("System.", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task Malformed_JSON_is_a_400_with_an_explanation(string environment)
    {
        var (status, error, _) = await PostRevisionAsync(environment, "{not json", Json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("JSON", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task A_missing_body_is_a_400_with_an_explanation(string environment)
    {
        var (status, error, field) = await PostRevisionAsync(environment, "", Json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Null(field);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task A_body_without_a_content_type_is_a_415_that_says_what_to_send(string environment)
    {
        var (status, error, _) = await PostRevisionAsync(environment, "{}", contentType: null);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, status);
        Assert.Contains("application/json", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task A_body_of_another_content_type_stays_a_415(string environment)
    {
        // Routing refuses it before the endpoint runs, so there is no exception to describe.
        var (status, _, _) = await PostRevisionAsync(environment, "hello", "text/plain");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, status);
    }

    private async Task<(HttpStatusCode Status, string Error, string? Field)> PostRevisionAsync(
        string environment, string body, string? contentType)
    {
        using var host = _factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        var tenantId = Guid.NewGuid();
        using var client = host.CreateClient();
        using (var signedIn = _factory.CreateAuthenticatedHumanClient(tenantId, Guid.NewGuid()))
            foreach (var header in signedIn.DefaultRequestHeaders)
                client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);

        using var content = new StringContent(body, Encoding.UTF8, contentType ?? Json);
        if (contentType is null)
            content.Headers.ContentType = null;
        using var response = await client.PostAsync($"/tenants/{tenantId}/knowledge/{Guid.NewGuid()}/revisions", content);
        var text = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(text))
            return (response.StatusCode, "", null);
        using var json = JsonDocument.Parse(text);
        return (response.StatusCode,
            json.RootElement.TryGetProperty("error", out var error) ? error.GetString() ?? "" : "",
            json.RootElement.TryGetProperty("field", out var field) ? field.GetString() : null);
    }
}
