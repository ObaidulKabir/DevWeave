namespace DevWeave.Application.Assistant;

public enum AssistantMessageRole
{
    User = 1,
    Assistant = 2,
}

public sealed record AssistantMessage(AssistantMessageRole Role, string Text);

/// <summary>
/// One request to the model. <see cref="System"/> carries the stable instructions and project context first, so the
/// provider can cache it across requests; the messages follow.
/// </summary>
public sealed record AssistantModelRequest(
    string Model,
    string System,
    IReadOnlyList<AssistantMessage> Messages,
    int MaxTokens,
    string? Effort = null);

public sealed record AssistantModelResult(string Text, string StopReason, AssistantTokenUsage Usage)
{
    public bool Refused => string.Equals(StopReason, "refusal", StringComparison.OrdinalIgnoreCase);
}

public enum AssistantProviderFailure
{
    /// <summary>No key is configured, or the provider rejected it.</summary>
    NotConfigured = 1,
    RateLimited = 2,
    /// <summary>The provider could not be reached or failed on its side.</summary>
    Unavailable = 3,
    /// <summary>The provider refused the request as invalid.</summary>
    Rejected = 4,
}

public sealed class AssistantProviderException(AssistantProviderFailure failure, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public AssistantProviderFailure Failure { get; } = failure;
}

/// <summary>
/// The one place DevWeave talks to a model provider. The application layer depends only on this port, so the provider
/// SDK stays in Infrastructure and the model or provider can change by configuration.
/// </summary>
public interface IAssistantModel
{
    Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default);
}
