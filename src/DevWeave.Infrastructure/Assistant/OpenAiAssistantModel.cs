using System.ClientModel;
using DevWeave.Application.Assistant;
using OpenAI.Chat;

namespace DevWeave.Infrastructure.Assistant;

/// <summary>
/// A model provider behind <see cref="IAssistantModel"/>: OpenAI through its official .NET SDK. The key comes from
/// the platform's environment (OPENAI_API_KEY, or Assistant__ApiKey / Assistant__Secondary__ApiKey depending on
/// which slot it is configured in), never from tenant data or the database. Without a key the gateway refuses every
/// call with a "not configured" failure instead of guessing. May be used as either the primary or the secondary
/// gateway behind <see cref="FallbackAssistantModel"/> - see Program.cs's BuildAssistantGateway - so its request
/// shape mirrors <see cref="AnthropicAssistantModel"/>'s: one system instruction plus a short message list, no tools
/// or structured output.
/// </summary>
public sealed class OpenAiAssistantModel : IAssistantModel
{
    private readonly ChatClient? _client;
    private readonly string _model;

    public OpenAiAssistantModel(string? apiKey, string model)
    {
        _client = string.IsNullOrWhiteSpace(apiKey) ? null : new ChatClient(model: model, apiKey: apiKey);
        _model = model;
    }

    public string ProviderName => "openai";

    public async Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default)
    {
        if (_client is null)
            throw new AssistantProviderException(AssistantProviderFailure.NotConfigured,
                "No model provider key is configured on this DevWeave server. Set OPENAI_API_KEY for the API.");

        var messages = new List<ChatMessage> { new SystemChatMessage(request.System) };
        messages.AddRange(request.Messages.Select(ToMessage));
        var options = new ChatCompletionOptions { MaxOutputTokenCount = request.MaxTokens };

        ClientResult<ChatCompletion> response;
        try
        {
            response = await _client.CompleteChatAsync(messages, options, ct);
        }
        catch (ClientResultException ex) when (ex.Status is 401 or 403)
        {
            throw new AssistantProviderException(AssistantProviderFailure.NotConfigured,
                $"The model provider rejected the configured key: {ex.Message}", ex);
        }
        catch (ClientResultException ex) when (ex.Status == 429)
        {
            throw new AssistantProviderException(AssistantProviderFailure.RateLimited,
                $"The model provider is busy. Try again in a moment. ({ex.Message})", ex);
        }
        catch (ClientResultException ex) when (ex.Status >= 500)
        {
            throw new AssistantProviderException(AssistantProviderFailure.Unavailable,
                $"The model provider had a problem. Try again in a moment. ({ex.Message})", ex);
        }
        catch (ClientResultException ex)
        {
            // Covers a request OpenAI refused as invalid, including an account out of credit or quota, where
            // ex.Message already carries the provider's own wording.
            throw new AssistantProviderException(AssistantProviderFailure.Rejected,
                $"The model provider refused the request: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && ct.IsCancellationRequested is false)
        {
            throw new AssistantProviderException(AssistantProviderFailure.Unavailable,
                $"The model provider could not be reached: {ex.Message}", ex);
        }

        var completion = response.Value;
        var text = string.Concat(completion.Content.Select(part => part.Text));
        var usage = new AssistantTokenUsage(
            completion.Usage.InputTokenCount,
            completion.Usage.OutputTokenCount,
            // OpenAI does not charge extra to create a cache entry: writing one costs the same as a plain input
            // token, so there is nothing distinct to report here. Only the discounted read is tracked.
            0,
            completion.Usage.InputTokenDetails?.CachedTokenCount ?? 0);
        // OpenAI has no "refusal" stop reason of its own; a safety filter stopping the response is the closest
        // match, so it is reported the same way Anthropic reports a declined request, keeping Refused meaningful
        // for whichever provider actually answered.
        var stopReason = completion.FinishReason == ChatFinishReason.ContentFilter ? "refusal" : completion.FinishReason.ToString();
        return new AssistantModelResult(ProviderName, _model, text, stopReason, usage);
    }

    private static ChatMessage ToMessage(AssistantMessage message) => message.Role == AssistantMessageRole.User
        ? new UserChatMessage(message.Text)
        : new AssistantChatMessage(message.Text);
}
