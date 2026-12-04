namespace DevWeave.Application.Assistant;

/// <summary>
/// Tries the primary gateway; if it refuses for any reason (not configured, rate limited, down, out of credit) and a
/// secondary is configured, tries that instead. The secondary's own result is billed and audited as what it is, with
/// <see cref="AssistantModelResult.FailedOverFrom"/> naming the primary and why it did not answer, so a provider
/// outage degrades the assistant's cost and model rather than stopping it. Pure composition, no provider SDK of its
/// own, so it stays in the application layer alongside the port it implements.
/// </summary>
public sealed class FallbackAssistantModel(IAssistantModel primary, IAssistantModel? secondary) : IAssistantModel
{
    /// <summary>The identity DevWeave expects to answer in the normal case; a failover is the exception, reported per call.</summary>
    public string ProviderName => primary.ProviderName;

    public async Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default)
    {
        if (secondary is null)
            return await primary.CompleteAsync(request, ct);

        try
        {
            return await primary.CompleteAsync(request, ct);
        }
        catch (AssistantProviderException primaryFailure)
        {
            try
            {
                var result = await secondary.CompleteAsync(request, ct);
                return result with { FailedOverFrom = $"{primary.ProviderName}: {primaryFailure.Message}" };
            }
            catch (AssistantProviderException secondaryFailure)
            {
                // Both are down: the secondary's failure kind decides the HTTP status, but the message says both,
                // since an operator needs the primary's reason too, not only the one that happened to answer last.
                throw new AssistantProviderException(secondaryFailure.Failure,
                    $"{primary.ProviderName} failed ({primaryFailure.Message}), and the fallback {secondary.ProviderName} also failed: {secondaryFailure.Message}",
                    secondaryFailure);
            }
        }
    }
}
