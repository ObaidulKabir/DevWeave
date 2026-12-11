using DevWeave.Application.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Api.Security;

/// <summary>
/// An agent that an Owner or Admin stopped in a project gets no answer there but that it was stopped (rule 11 of
/// docs/control-plane-rules.md). The MCP server says so itself, in the form its clients can read.
/// </summary>
public sealed class AgentStopMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (AgentRuntimeOwnership.IsAgent(context) &&
            !(context.Request.Path.Value ?? string.Empty).Contains("/mcp", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(context.Request.RouteValues["tenantId"]?.ToString(), out var tenantId) &&
            Guid.TryParse(context.Request.RouteValues["projectId"]?.ToString(), out var projectId) &&
            await context.RequestServices.GetRequiredService<AgentStops>().IsStoppedAsync(
                new TenantId(tenantId), new ProjectId(projectId), AuthenticatedPrincipal.GetId(context), context.RequestAborted))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = AgentStops.Stopped }, context.RequestAborted);
            return;
        }

        await next(context);
    }
}
