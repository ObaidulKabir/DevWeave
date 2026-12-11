using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;

namespace DevWeave.Api.Security;

/// <summary>
/// An agent's token works only as long as the key it was made with (rule 6 of docs/control-plane-rules.md). A token lives
/// for an hour, so every request checks that the key was not revoked or disabled and did not expire in the meantime. This
/// covers MCP and REST alike. It runs after <see cref="TenantContextMiddleware"/>, because keys are stored per tenant.
/// </summary>
public sealed class AgentKeyMiddleware(RequestDelegate next)
{
    public const string KeyNoLongerWorks =
        "The key this token was made with no longer works. Sign in again with a working key, or ask an Owner or Admin for one.";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true ||
            !string.Equals(context.User.FindFirst(AuthClaims.PrincipalType)?.Value, nameof(PrincipalType.AiAgent), StringComparison.Ordinal) ||
            await KeyStillWorksAsync(context))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
        await context.Response.WriteAsJsonAsync(new { error = KeyNoLongerWorks }, context.RequestAborted);
    }

    private static async Task<bool> KeyStillWorksAsync(HttpContext context)
    {
        if (!Guid.TryParse(context.User.FindFirst(AuthClaims.TenantId)?.Value, out var tenantId) ||
            !Guid.TryParse(context.User.FindFirst(AuthClaims.PrincipalId)?.Value, out var agentId) ||
            !Guid.TryParse(context.User.FindFirst(AuthClaims.CredentialId)?.Value, out var credentialId))
            return false;

        var credential = await context.RequestServices.GetRequiredService<IAgentCredentialRepository>()
            .GetByIdAsync(new TenantId(tenantId), new AgentCredentialId(credentialId), context.RequestAborted);
        return credential is not null && credential.AgentId == new PrincipalId(agentId) && credential.IsActive(DateTimeOffset.UtcNow);
    }
}
