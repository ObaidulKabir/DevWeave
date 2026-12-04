using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using DevWeave.Application.Assistant;

namespace DevWeave.Infrastructure.Assistant;

/// <summary>
/// The model provider behind <see cref="IAssistantModel"/>: Claude through the official Anthropic SDK. The key comes
/// from the platform's environment (ANTHROPIC_API_KEY, or Assistant__ApiKey), never from tenant data or the database.
/// Without a key the gateway refuses every call with a "not configured" failure instead of guessing.
/// </summary>
public sealed class AnthropicAssistantModel : IAssistantModel
{
    private readonly AnthropicClient? _client;

    public AnthropicAssistantModel(string? apiKey)
    {
        _client = string.IsNullOrWhiteSpace(apiKey) ? null : new AnthropicClient { ApiKey = apiKey };
    }

    public async Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default)
    {
        if (_client is null)
            throw new AssistantProviderException(AssistantProviderFailure.NotConfigured,
                "No model provider key is configured on this DevWeave server. Set ANTHROPIC_API_KEY for the API.");

        var parameters = new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = request.MaxTokens,
            // The stable instructions and project context go first, marked for caching, so follow-up requests that
            // share them are cheaper and faster.
            System = new List<TextBlockParam>
            {
                new() { Text = request.System, CacheControl = new CacheControlEphemeral() },
            },
            Messages = request.Messages.Select(ToParam).ToList(),
        };
        if (EffortFrom(request.Effort) is { } effort)
            parameters = parameters with { OutputConfig = new OutputConfig { Effort = effort } };

        Message response;
        try
        {
            response = await _client.Messages.Create(parameters, ct);
        }
        catch (AnthropicUnauthorizedException ex)
        {
            throw new AssistantProviderException(AssistantProviderFailure.NotConfigured, "The model provider rejected the configured key.", ex);
        }
        catch (AnthropicForbiddenException ex)
        {
            throw new AssistantProviderException(AssistantProviderFailure.NotConfigured, "The configured key may not use this model.", ex);
        }
        catch (AnthropicRateLimitException ex)
        {
            throw new AssistantProviderException(AssistantProviderFailure.RateLimited, "The model provider is busy. Try again in a moment.", ex);
        }
        catch (Anthropic5xxException ex)
        {
            throw new AssistantProviderException(AssistantProviderFailure.Unavailable, "The model provider had a problem. Try again in a moment.", ex);
        }
        catch (AnthropicIOException ex)
        {
            throw new AssistantProviderException(AssistantProviderFailure.Unavailable, "The model provider could not be reached.", ex);
        }
        catch (AnthropicApiException ex)
        {
            throw new AssistantProviderException(AssistantProviderFailure.Rejected, "The model provider refused the request.", ex);
        }

        var text = string.Concat(response.Content.Select(block => block.Value).OfType<TextBlock>().Select(block => block.Text));
        var usage = new AssistantTokenUsage(
            response.Usage.InputTokens,
            response.Usage.OutputTokens,
            response.Usage.CacheCreationInputTokens ?? 0,
            response.Usage.CacheReadInputTokens ?? 0);
        return new AssistantModelResult(text, response.StopReason?.ToString() ?? "", usage);
    }

    private static MessageParam ToParam(AssistantMessage message) => message.Role == AssistantMessageRole.User
        ? new UserMessageParam { Content = message.Text }
        : new AssistantMessageParam { Content = message.Text };

    private static Effort? EffortFrom(string? effort) => effort?.ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "max" => Effort.Max,
        _ => null,
    };
}
