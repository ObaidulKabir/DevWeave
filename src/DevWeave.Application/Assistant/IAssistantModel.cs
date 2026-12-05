namespace DevWeave.Application.Assistant;

public enum AssistantMessageRole
{
    User = 1,
    Assistant = 2,
}

public sealed record AssistantMessage(AssistantMessageRole Role, string Text);

/// <summary>
/// One request to the model. <see cref="System"/> carries the stable instructions and project context first, so the
/// provider can cache it across requests; the messages follow. The model itself is not named here: each
/// <see cref="IAssistantModel"/> already knows which model it speaks for, so the same request can be retried on a
/// different provider without the caller choosing a model name that provider does not have.
/// </summary>
public sealed record AssistantModelRequest(
    string System,
    IReadOnlyList<AssistantMessage> Messages,
    int MaxTokens,
    string? Effort = null);

/// <summary>
/// <see cref="Provider"/> and <see cref="Model"/> say who actually answered, so billing and audit reflect the real
/// call even when a fallback gateway served it. <see cref="FailedOverFrom"/> is set only then: the provider that was
/// tried first and why it did not answer.
/// </summary>
public sealed record AssistantModelResult(
    string Provider,
    string Model,
    string Text,
    string StopReason,
    AssistantTokenUsage Usage,
    string? FailedOverFrom = null)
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
    /// <summary>The provider refused the request as invalid, for example out of credit.</summary>
    Rejected = 4,
}

public sealed class AssistantProviderException(AssistantProviderFailure failure, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public AssistantProviderFailure Failure { get; } = failure;
}

/// <summary>
/// One place DevWeave talks to a model provider. The application layer depends only on this port, so a provider SDK
/// stays in Infrastructure and which model or provider answers can change by configuration, including composing more
/// than one gateway behind <see cref="FallbackAssistantModel"/>.
/// </summary>
public interface IAssistantModel
{
    /// <summary>A short, stable name for this gateway's provider, for example "anthropic" or "openai".</summary>
    string ProviderName { get; }

    Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default);
}
