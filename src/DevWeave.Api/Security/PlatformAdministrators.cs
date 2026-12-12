using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace DevWeave.Api.Security;

/// <summary>Who runs the platform. The server's own settings say it, and nothing a caller brings does.</summary>
public interface IPlatformAdministrators
{
    bool Includes(Guid principalId);
}

/// <summary>
/// The people named in <c>Platform:Administrators</c>, as principal ids separated by commas or spaces. Nobody is named until
/// somebody writes them there.
/// </summary>
public sealed class ConfiguredPlatformAdministrators(IConfiguration configuration) : IPlatformAdministrators
{
    private readonly HashSet<Guid> _named = (configuration["Platform:Administrators"] ?? string.Empty)
        .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
        .Select(entry => Guid.TryParse(entry, out var id) ? id : Guid.Empty)
        .Where(id => id != Guid.Empty)
        .ToHashSet();

    public bool Includes(Guid principalId) => _named.Contains(principalId);
}

/// <summary>
/// Gives the platform administrator claim to the named people and takes it from everyone else, whatever their token says, so
/// that every place that reads the claim agrees.
/// </summary>
public sealed class PlatformAdministratorClaims(IPlatformAdministrators administrators) : IClaimsTransformation
{
    public const string ClaimType = "platform_admin";

    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        var named = principal.FindFirst(AuthClaims.PrincipalType)?.Value == "Human" &&
            Guid.TryParse(principal.FindFirst(AuthClaims.PrincipalId)?.Value, out var id) && administrators.Includes(id);
        var claims = principal.FindAll(ClaimType).ToList();
        if (named ? claims is [{ Value: "true" }] : claims.Count == 0)
            return Task.FromResult(principal);

        var changed = principal.Clone();
        foreach (var identity in changed.Identities)
        {
            foreach (var claim in identity.FindAll(ClaimType).ToList())
                identity.RemoveClaim(claim);
        }

        if (named && changed.Identity is ClaimsIdentity first)
            first.AddClaim(new Claim(ClaimType, "true"));
        return Task.FromResult(changed);
    }
}
