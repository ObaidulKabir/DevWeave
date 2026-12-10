using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Mcp.Protocol;

namespace DevWeave.Api.Security;

/// <summary>
/// The agent capabilities a project route needs. An active grant for any one of them on the route's
/// project is enough. A route with an MCP twin takes that tool's rule, so REST and MCP cannot drift apart.
/// </summary>
public sealed class AgentGrantRequirement
{
    private AgentGrantRequirement(IReadOnlyCollection<AgentCapability> capabilities) => Capabilities = capabilities;

    public IReadOnlyCollection<AgentCapability> Capabilities { get; }

    public static AgentGrantRequirement Of(params AgentCapability[] capabilities) => new(capabilities);

    public static AgentGrantRequirement SameAsTool(string toolName) =>
        McpToolAuthorization.TryGetRequiredCapabilities(toolName, out var required)
            ? new AgentGrantRequirement(required)
            : throw new ArgumentException($"Unknown MCP tool '{toolName}'.", nameof(toolName));
}

public static class AgentProjectGrantConventions
{
    /// <summary>
    /// Holds every agent call in the group to an active grant on the route's project. Routes without their
    /// own <see cref="AgentGrantRequirement"/> need <paramref name="fallback"/>. Humans pass through: the
    /// tenant membership middleware already checks them.
    /// </summary>
    public static RouteGroupBuilder RequireAgentProjectGrant(this RouteGroupBuilder group, AgentGrantRequirement fallback)
    {
        group.AddEndpointFilter(new AgentProjectGrantFilter(fallback));
        return group;
    }

    /// <summary>Overrides the group's fallback requirement for one route.</summary>
    public static TBuilder RequireAgentGrant<TBuilder>(this TBuilder builder, AgentGrantRequirement requirement)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(requirement);
}

/// <summary>
/// Agent tokens are not checked by the tenant membership middleware, so a project route that agents may
/// call must check the agent's grant itself. Without this, any agent in the tenant could act on any of its
/// projects over REST while the same action over MCP was refused.
/// </summary>
internal sealed class AgentProjectGrantFilter(AgentGrantRequirement fallback) : IEndpointFilter
{
    private const string ProjectSegment = "{projectId:guid}";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!string.Equals(
                http.User.FindFirst(AuthClaims.PrincipalType)?.Value,
                nameof(PrincipalType.AiAgent),
                StringComparison.Ordinal))
        {
            return await next(context);
        }

        if (!Guid.TryParse(http.Request.RouteValues["tenantId"]?.ToString(), out var tenantId) ||
            !Guid.TryParse(http.Request.RouteValues["projectId"]?.ToString(), out var projectId))
        {
            return Results.NotFound();
        }

        var requirement = http.GetEndpoint()?.Metadata.GetMetadata<AgentGrantRequirement>() ?? fallback;
        try
        {
            await McpToolAuthorization.EnsureHasGrantAsync(
                http.RequestServices.GetRequiredService<IAgentGrantRepository>(),
                new TenantId(tenantId),
                new ProjectId(projectId),
                AuthenticatedPrincipal.GetId(http),
                Describe(http),
                requirement.Capabilities,
                http.RequestAborted);
        }
        catch (McpMissingGrantException missing)
        {
            // An explicit JSON 403: the bearer Forbid result turns into HTTP 500 here.
            return Results.Json(
                new
                {
                    error = missing.Message,
                    reason = missing.Reason,
                    requiredCapabilities = missing.RequiredCapabilities,
                    activeCapabilities = missing.ActiveCapabilities,
                    hint = missing.Hint,
                },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }

    /// <summary>Names the route the way an agent wrote it, for example <c>POST /coordination/change-sets</c>.</summary>
    private static string Describe(HttpContext http)
    {
        var pattern = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value ?? string.Empty;
        var at = pattern.IndexOf(ProjectSegment, StringComparison.Ordinal);
        var route = at >= 0 ? pattern[(at + ProjectSegment.Length)..] : pattern;
        return $"{http.Request.Method} {route}";
    }
}
