using DevWeave.Api.Security;
using DevWeave.Application.Platform;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// The platform's view across tenants (ADR-006): it watches, and changes nothing. Only the people the server's settings name
/// get in, and it is off unless people sign in through an identity provider.
/// </summary>
public static class PlatformEndpoints
{
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/platform").RequireAuthorization(ApiAuthorizationPolicies.PlatformAdministrator);

        group.MapGet("/access", (IConfiguration configuration) => Results.Ok(new { dashboard = IsOn(configuration) }));
        group.MapGet("/figures", async (IConfiguration configuration, IPlatformFigures figures, CancellationToken ct) =>
            IsOn(configuration) ? Results.Ok(await figures.ReadAsync(ct)) : Results.NotFound());

        return endpoints;
    }

    private static bool IsOn(IConfiguration configuration) => !string.IsNullOrWhiteSpace(configuration["Auth:Oidc:Authority"]);
}
