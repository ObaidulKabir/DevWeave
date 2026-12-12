using System.Security.Claims;
using DevWeave.Api.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DevWeave.Api.IntegrationTests;

/// <summary>The server's settings, not a token, say who runs the platform (ADR-006).</summary>
public sealed class PlatformAdministratorTests
{
    private static readonly Guid Named = Guid.NewGuid();

    private static PlatformAdministratorClaims Claims(string? setting) => new(new ConfiguredPlatformAdministrators(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Platform:Administrators"] = setting }).Build()));

    private static ClaimsPrincipal Caller(Guid id, bool claims, string type = "Human") => new(new ClaimsIdentity(
        [
            new Claim(AuthClaims.PrincipalId, id.ToString()),
            new Claim(AuthClaims.PrincipalType, type),
            .. claims ? new[] { new Claim("platform_admin", "true") } : [],
        ], "test"));

    private static async Task<bool> IsAdministratorAsync(string? setting, ClaimsPrincipal caller) =>
        (await Claims(setting).TransformAsync(caller)).HasClaim("platform_admin", "true");

    [Fact]
    public async Task Only_a_person_the_settings_name_is_a_platform_administrator()
    {
        var setting = $"{Guid.NewGuid()}, {Named}";
        Assert.True(await IsAdministratorAsync(setting, Caller(Named, claims: false)));
        Assert.True(await IsAdministratorAsync(setting, Caller(Named, claims: true)));
        Assert.False(await IsAdministratorAsync(setting, Caller(Guid.NewGuid(), claims: true)));
        Assert.False(await IsAdministratorAsync(setting, Caller(Named, claims: true, type: "AiAgent")));
        Assert.False(await IsAdministratorAsync(null, Caller(Named, claims: true)));
        Assert.False(await IsAdministratorAsync("not-an-id", Caller(Named, claims: true)));
    }

    [Fact]
    public async Task Asking_twice_changes_nothing()
    {
        var claims = Claims(Named.ToString());
        var once = await claims.TransformAsync(Caller(Named, claims: false));
        var twice = await claims.TransformAsync(once);
        Assert.Single(twice.FindAll("platform_admin"));
    }
}
