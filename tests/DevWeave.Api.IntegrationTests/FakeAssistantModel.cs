using DevWeave.Application.Assistant;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Stands in for the model provider in tests, so no test ever calls the real API or spends money. Tests set the next
/// usage or failure and read back what was asked.
/// </summary>
public sealed class FakeAssistantModel : IAssistantModel
{
    private readonly object _gate = new();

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
            return Task.FromResult(new AssistantModelResult(NextText, NextStopReason, NextUsage));
        }
    }
}
