using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Assistant;

public sealed record AssistantUsageRecordId(Guid Value)
{
    public static AssistantUsageRecordId New() => new(Guid.NewGuid());
}

public enum AssistantOutcome
{
    Succeeded = 1,
    /// <summary>The model declined to answer. Tokens were still used and are still billed.</summary>
    Refused = 2,
}

/// <summary>
/// One call to the model provider made for a person, with what it cost the platform and what the tenant is billed.
/// Both amounts are stored so the margin can be audited line by line, and the rate card and margin that applied are
/// recorded so a later price change never rewrites what was billed.
/// </summary>
public sealed class AssistantUsageRecord
{
    public AssistantUsageRecordId Id { get; private set; } = null!;
    public TenantId TenantId { get; private set; } = null!;
    public ProjectId? ProjectId { get; private set; }
    public PrincipalId RequestedBy { get; private set; } = null!;
    /// <summary>What the call was for, for example "connection-test" or "explain".</summary>
    public string Purpose { get; private set; } = "";
    public string Model { get; private set; } = "";
    public long InputTokens { get; private set; }
    public long OutputTokens { get; private set; }
    public long CacheWriteTokens { get; private set; }
    public long CacheReadTokens { get; private set; }
    public decimal ProviderCostUsd { get; private set; }
    public decimal BilledUsd { get; private set; }
    public decimal MarginRate { get; private set; }
    /// <summary>Which rate card priced this call, for example "claude-sonnet-5@2026-12-01".</summary>
    public string RateCard { get; private set; } = "";
    public AssistantOutcome Outcome { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset EndedAt { get; private set; }

    private AssistantUsageRecord() { }

    public static AssistantUsageRecord Record(TenantId tenant, ProjectId? project, PrincipalId requestedBy, string purpose,
        string model, long inputTokens, long outputTokens, long cacheWriteTokens, long cacheReadTokens,
        decimal providerCostUsd, decimal billedUsd, decimal marginRate, string rateCard, AssistantOutcome outcome,
        DateTimeOffset startedAt, DateTimeOffset endedAt)
    {
        if (string.IsNullOrWhiteSpace(purpose) || purpose.Length > 50)
            throw new ArgumentException("A usage record needs a purpose of at most 50 characters.");
        if (string.IsNullOrWhiteSpace(model) || model.Length > 100 || string.IsNullOrWhiteSpace(rateCard) || rateCard.Length > 150)
            throw new ArgumentException("A usage record needs the model and the rate card that priced it.");
        if (inputTokens < 0 || outputTokens < 0 || cacheWriteTokens < 0 || cacheReadTokens < 0 ||
            providerCostUsd < 0 || billedUsd < providerCostUsd || marginRate < 0)
            throw new ArgumentException("Token counts and amounts cannot be negative, and the billed amount includes the provider cost.");
        if (endedAt < startedAt)
            throw new ArgumentException("A call cannot end before it starts.");

        return new AssistantUsageRecord
        {
            Id = AssistantUsageRecordId.New(), TenantId = tenant, ProjectId = project, RequestedBy = requestedBy,
            Purpose = purpose, Model = model, InputTokens = inputTokens, OutputTokens = outputTokens,
            CacheWriteTokens = cacheWriteTokens, CacheReadTokens = cacheReadTokens, ProviderCostUsd = providerCostUsd,
            BilledUsd = billedUsd, MarginRate = marginRate, RateCard = rateCard, Outcome = outcome,
            StartedAt = startedAt, EndedAt = endedAt,
        };
    }
}
