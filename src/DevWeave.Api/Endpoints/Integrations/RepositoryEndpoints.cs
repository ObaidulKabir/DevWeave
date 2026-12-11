using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.SourceControl;
using DevWeave.Contracts.SourceControl.V1;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Api.Endpoints.Integrations;

/// <summary>Connects a project to its GitHub repositories, and takes what GitHub sends about them.</summary>
public static class RepositoryEndpoints
{
    /// <summary>GitHub's messages about pull requests and tests are far smaller. Anybody may call the address, so there is a limit.</summary>
    private const int MaxMessageBytes = 1_000_000;
    /// <summary>A push lists its commits with the files each one changed, so it can be larger.</summary>
    private const int MaxPushBytes = 5_000_000;

    public static IEndpointRouteBuilder MapRepositoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}/projects/{projectId:guid}/repositories");
        group.MapGet("", ListAsync).RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPost("", ConnectAsync).RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapDelete("/{repositoryId:guid}", DisconnectAsync).RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapPut("/{repositoryId:guid}/allowed-data", AllowDataAsync).RequireAuthorization(ApiAuthorizationPolicies.Human);
        // GitHub has no DevWeave account. The signature on each message is what lets it in.
        group.MapPost("/{repositoryId:guid}/github", ReceiveAsync).AllowAnonymous();
        return endpoints;
    }

    private static async Task<IResult> ListAsync(Guid tenantId, Guid projectId, HttpContext http, ManageRepositories repositories, CancellationToken ct)
    {
        try
        {
            var connected = await repositories.ListAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), ct);
            return Results.Ok(connected.Select(Map).ToArray());
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> ConnectAsync(Guid tenantId, Guid projectId, ConnectRepositoryRequest request, HttpContext http,
        ManageRepositories repositories, CancellationToken ct)
    {
        try
        {
            var connected = await repositories.ConnectAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), request.Repository, ct);
            return Results.Ok(new ConnectedRepositoryResponse(Map(connected.Connection), connected.Secret));
        }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private static async Task<IResult> DisconnectAsync(Guid tenantId, Guid projectId, Guid repositoryId, HttpContext http,
        ManageRepositories repositories, CancellationToken ct)
    {
        try
        {
            await repositories.DisconnectAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new(repositoryId), ct);
            return Results.NoContent();
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> AllowDataAsync(Guid tenantId, Guid projectId, Guid repositoryId, AllowedRepositoryDataRequest request,
        HttpContext http, ManageRepositories repositories, CancellationToken ct)
    {
        try
        {
            var connection = await repositories.AllowDataAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), new(repositoryId),
                request.PullRequestTitles, request.ChangedPaths, ct);
            return Results.Ok(Map(connection));
        }
        catch (NotFoundException) { return Results.NotFound(); }
    }

    private static async Task<IResult> ReceiveAsync(Guid tenantId, Guid projectId, Guid repositoryId, HttpRequest request,
        ReceiveGitHubMessage receive, CancellationToken ct)
    {
        if (await ReadAsync(request, request.Headers["X-GitHub-Event"] == "push" ? MaxPushBytes : MaxMessageBytes, ct) is not { } body)
            return Answer(StatusCodes.Status413PayloadTooLarge, "This message is too large. DevWeave only needs pull requests, check runs, statuses and pushes of an ordinary size.");
        var reply = await receive.ExecuteAsync(new(tenantId), new(projectId), new(repositoryId), request.Headers["X-GitHub-Event"],
            request.Headers["X-Hub-Signature-256"], request.ContentType, body, ct);
        return Answer(reply.Answer switch
        {
            GitHubAnswer.Taken => StatusCodes.Status200OK,
            GitHubAnswer.NotNeeded => StatusCodes.Status202Accepted,
            GitHubAnswer.NotConnected => StatusCodes.Status404NotFound,
            GitHubAnswer.NotSigned => StatusCodes.Status401Unauthorized,
            GitHubAnswer.OtherRepository => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status400BadRequest,
        }, reply.Says);

        static IResult Answer(int status, string says) => Results.Json(new { message = says }, statusCode: status);
    }

    /// <summary>The message exactly as it was sent, because that is what is signed. Null when it is too large.</summary>
    private static async Task<byte[]?> ReadAsync(HttpRequest request, int most, CancellationToken ct)
    {
        if (request.ContentLength > most)
            return null;
        using var buffer = new MemoryStream();
        var part = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(part, ct)) > 0)
        {
            if (buffer.Length + read > most)
                return null;
            buffer.Write(part, 0, read);
        }
        return buffer.ToArray();
    }

    private static RepositoryResponse Map(RepositoryConnection connection) => new(connection.Id.Value, connection.Repository,
        $"/tenants/{connection.TenantId.Value}/projects/{connection.ProjectId.Value}/repositories/{connection.Id.Value}/github",
        connection.ConnectedAt, connection.LastHeardAt, connection.PullRequestTitles, connection.ChangedPaths, connection.LastPushAt);
}
