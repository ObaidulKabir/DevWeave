using DevWeave.Application.Assistant;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Stands in for a model provider gateway in tests, so no test ever calls a real API or spends money. Tests set the
/// next usage or failure and read back what was asked. Registered twice in the test host (see
/// <see cref="FakeSecondaryAssistantModel"/>) and composed behind a real <see cref="FallbackAssistantModel"/>, so a
/// test can make the primary fail and assert the secondary answered, exactly as the live wiring does.
/// </summary>
public class FakeAssistantModel : IAssistantModel
{
    private readonly object _gate = new();

    public virtual string ProviderName => "anthropic";
    private string DefaultModel => ProviderName == "anthropic" ? "claude-sonnet-5" : "gpt-4o-mini";

    public int Calls { get; private set; }
    public AssistantModelRequest? LastRequest { get; private set; }
    public AssistantTokenUsage NextUsage { get; set; } = new(1000, 20, 0, 0);
    public string NextText { get; set; } = "The DevWeave assistant is working.";
    public string NextStopReason { get; set; } = "end_turn";
    public AssistantProviderException? NextFailure { get; set; }

    public void Reset()
    {
        lock (_gate)
        {
            Calls = 0;
            LastRequest = null;
            NextUsage = new AssistantTokenUsage(1000, 20, 0, 0);
            NextText = "The DevWeave assistant is working.";
            NextStopReason = "end_turn";
            NextFailure = null;
        }
    }

    public Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default)
    {
        lock (_gate)
        {
            Calls++;
            LastRequest = request;
            if (NextFailure is { } failure)
                throw failure;
            return Task.FromResult(new AssistantModelResult(ProviderName, DefaultModel, NextText, NextStopReason, NextUsage));
        }
    }
}

/// <summary>The fallback fake, a distinct type purely so the test host can resolve primary and secondary independently.</summary>
public sealed class FakeSecondaryAssistantModel : FakeAssistantModel
{
    public override string ProviderName => "openai";
}
