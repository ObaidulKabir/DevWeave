using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;

namespace DevWeave.Api;

/// <summary>
/// Answers a request the API could not read (malformed JSON, a value of the wrong type, no body, the wrong content
/// type) with the 4xx it deserves and a body that says what to fix, in the API's usual { error } shape plus the field.
/// Without it the same mistake was a 500 in Development and an empty 400 elsewhere. The framework's own message is not
/// passed on, because it names the server's types.
/// </summary>
internal sealed class UnreadableRequestHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException unreadable)
            return false;

        var field = FieldOf(unreadable.InnerException as JsonException);
        httpContext.Response.StatusCode = unreadable.StatusCode;
        await httpContext.Response.WriteAsJsonAsync(
            new { error = Describe(httpContext, unreadable, field), field }, cancellationToken);
        return true;
    }

    private static string Describe(HttpContext http, BadHttpRequestException unreadable, string? field)
    {
        // The exception handler clears the endpoint, but keeps the one that failed on its feature.
        var accepts = http.Features.Get<IExceptionHandlerFeature>()?.Endpoint?.Metadata.GetMetadata<IAcceptsMetadata>();
        switch (unreadable.StatusCode)
        {
            case StatusCodes.Status415UnsupportedMediaType:
                return $"Send the request body as {string.Join(" or ", accepts?.ContentTypes ?? ["application/json"])}.";
            case StatusCodes.Status413PayloadTooLarge:
                return "The request body is too large.";
        }

        if (field is not null)
            return $"The request body could not be read at \"{field}\": the value is not valid JSON or has the wrong type.";
        if (unreadable.InnerException is JsonException)
            return "The request body is not valid JSON, or is not the expected JSON object.";
        if (accepts is { IsOptional: false } && http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == false)
            return "This request needs a body.";
        return "A required value is missing from the request, or a query, route, header or form value has the wrong format.";
    }

    /// <summary>"$.items[0].name" as the caller knows it, "items[0].name"; null when the document itself is the problem.</summary>
    private static string? FieldOf(JsonException? exception)
    {
        var path = exception?.Path;
        if (string.IsNullOrEmpty(path) || path == "$")
            return null;
        return path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : path.TrimStart('$');
    }
}
