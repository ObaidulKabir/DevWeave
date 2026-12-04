using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;

namespace DevWeave.Domain.Assistant;

/// <summary>What the DevWeave assistant does when the workspace reaches a spending limit.</summary>
public enum AssistantLimitAction
{
    /// <summary>Keep answering, and say the limit has been passed.</summary>
    Warn = 1,
    /// <summary>Refuse new requests until the next period or a higher limit.</summary>
    Stop = 2,
}

/// <summary>
/// A workspace's settings for the DevWeave assistant. It is off until an Owner or Admin turns it on, because turning it
/// on sends project content to an outside model provider. Restricted content is never shared, whatever the setting.
/// </summary>
public sealed class AssistantSettings
{
    /// <summary>Applies until an admin sets a monthly budget, so an enabled workspace can never spend without a cap.</summary>
    public const decimal DefaultMonthlyBudgetUsd = 20m;
    public const decimal MaxBudgetUsd = 100_000m;

    public TenantId TenantId { get; private set; } = null!;
    public bool Enabled { get; private set; }
    /// <summary>The highest classification of content the assistant may send to the provider.</summary>
    public Classification MaxClassification { get; private set; }
    /// <summary>Null until an admin sets one; <see cref="EffectiveMonthlyBudgetUsd"/> then uses the default cap.</summary>
    public decimal? MonthlyBudgetUsd { get; private set; }
    public decimal? DailyLimitPerPersonUsd { get; private set; }
    public AssistantLimitAction AtLimit { get; private set; }
    /// <summary>A revision saved from an assistant suggestion must be approved by a different person.</summary>
    public bool RequireSecondApprover { get; private set; }
    /// <summary>The principal the assistant's work is attributed to in this workspace, created the first time it is turned on.</summary>
    public PrincipalId? AssistantPrincipalId { get; private set; }
    public PrincipalId? UpdatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }

    private AssistantSettings() { }

    /// <summary>The settings a workspace has before anyone changes them: off, Internal, default cap, stop at the limit, second approver on.</summary>
    public static AssistantSettings Default(TenantId tenant) => new()
    {
        TenantId = tenant,
        Enabled = false,
        MaxClassification = Classification.Internal,
        MonthlyBudgetUsd = null,
        DailyLimitPerPersonUsd = null,
        AtLimit = AssistantLimitAction.Stop,
        RequireSecondApprover = true,
    };

    public decimal EffectiveMonthlyBudgetUsd => MonthlyBudgetUsd ?? DefaultMonthlyBudgetUsd;

    public void Update(bool enabled, Classification maxClassification, decimal? monthlyBudgetUsd,
        decimal? dailyLimitPerPersonUsd, AssistantLimitAction atLimit, bool requireSecondApprover,
        PrincipalId actor, DateTimeOffset at)
    {
        if (!Enum.IsDefined(maxClassification) || maxClassification == Classification.Restricted)
            throw new ArgumentException("The assistant may see Public, Internal or Confidential content. Restricted content is never shared.");
        if (monthlyBudgetUsd is < 0 or > MaxBudgetUsd)
            throw new ArgumentException($"The monthly budget must be between $0 and ${MaxBudgetUsd:N0}.");
        if (dailyLimitPerPersonUsd is <= 0 or > MaxBudgetUsd)
            throw new ArgumentException("The daily limit per person must be more than $0, or left empty for no daily limit.");
        if (!Enum.IsDefined(atLimit))
            throw new ArgumentException("At the limit, the assistant can either warn or stop.");
        if (enabled && AssistantPrincipalId is null)
            throw new InvalidOperationException("The assistant needs its identity before it can be turned on.");

        Enabled = enabled;
        MaxClassification = maxClassification;
        MonthlyBudgetUsd = monthlyBudgetUsd is null ? null : decimal.Round(monthlyBudgetUsd.Value, 2, MidpointRounding.AwayFromZero);
        DailyLimitPerPersonUsd = dailyLimitPerPersonUsd is null ? null : decimal.Round(dailyLimitPerPersonUsd.Value, 2, MidpointRounding.AwayFromZero);
        AtLimit = atLimit;
        RequireSecondApprover = requireSecondApprover;
        UpdatedBy = actor;
        UpdatedAt = at;
    }

    public void BindIdentity(PrincipalId assistant)
    {
        if (AssistantPrincipalId is not null && AssistantPrincipalId != assistant)
            throw new InvalidOperationException("The assistant already has an identity in this workspace.");
        AssistantPrincipalId = assistant;
    }
}
