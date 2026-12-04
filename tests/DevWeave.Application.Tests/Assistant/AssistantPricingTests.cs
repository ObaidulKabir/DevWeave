using DevWeave.Application.Assistant;
using DevWeave.Domain.Assistant;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;

namespace DevWeave.Application.Tests.Assistant;

public class AssistantPricingTests
{
    private static readonly DateTimeOffset December = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static AssistantOptions Options() => new()
    {
        Model = "claude-sonnet-5",
        RateCards =
        [
            new AssistantRateCard { Model = "claude-sonnet-5", EffectiveFrom = December, InputPerMillion = 2m, OutputPerMillion = 10m, CacheWritePerMillion = 2.5m, CacheReadPerMillion = 0.2m },
            new AssistantRateCard { Model = "claude-sonnet-5", EffectiveFrom = December.AddMonths(2), InputPerMillion = 1m, OutputPerMillion = 5m, CacheWritePerMillion = 1.25m, CacheReadPerMillion = 0.1m },
        ],
        Margins =
        [
            new AssistantMargin { EffectiveFrom = December, Rate = 0.10m },
            new AssistantMargin { EffectiveFrom = December.AddMonths(3), Rate = 0.15m },
        ],
    };

    [Fact]
    public void Cost_counts_every_kind_of_token_and_the_tenant_pays_cost_plus_the_margin()
    {
        var price = AssistantPricing.Price(Options(), "claude-sonnet-5", new AssistantTokenUsage(1000, 100, 200, 300), December.AddDays(3));

        Assert.Equal(0.00356m, price.ProviderCostUsd);
        Assert.Equal(0.003916m, price.BilledUsd);
        Assert.Equal(0.10m, price.MarginRate);
        Assert.Equal("claude-sonnet-5@2026-12-01", price.RateCard);
    }

    [Fact]
    public void A_price_change_applies_from_its_date_and_never_reprices_earlier_calls()
    {
        var usage = new AssistantTokenUsage(1_000_000, 0, 0, 0);

        Assert.Equal(2m, AssistantPricing.Price(Options(), "claude-sonnet-5", usage, December.AddMonths(2).AddSeconds(-1)).ProviderCostUsd);
        Assert.Equal(1m, AssistantPricing.Price(Options(), "claude-sonnet-5", usage, December.AddMonths(2)).ProviderCostUsd);
        Assert.Equal(0.15m, AssistantPricing.Price(Options(), "claude-sonnet-5", usage, December.AddMonths(3)).MarginRate);
    }

    [Fact]
    public void A_model_or_date_without_a_price_is_refused_rather_than_billed_at_zero()
    {
        Assert.Throws<AssistantPricingException>(() =>
            AssistantPricing.Price(Options(), "claude-sonnet-5-5", new AssistantTokenUsage(1, 1, 0, 0), December));
        Assert.Throws<AssistantPricingException>(() =>
            AssistantPricing.Price(Options(), "claude-sonnet-5", new AssistantTokenUsage(1, 1, 0, 0), December.AddDays(-1)));
    }

    [Fact]
    public void Settings_start_safe_and_never_allow_restricted_content()
    {
        var tenant = new TenantId(Guid.NewGuid());
        var actor = new PrincipalId(Guid.NewGuid());
        var settings = AssistantSettings.Default(tenant);

        Assert.False(settings.Enabled);
        Assert.Equal(Classification.Internal, settings.MaxClassification);
        Assert.Equal(20m, settings.EffectiveMonthlyBudgetUsd);
        Assert.Equal(AssistantLimitAction.Stop, settings.AtLimit);
        Assert.True(settings.RequireSecondApprover);

        Assert.Throws<ArgumentException>(() => settings.Update(false, Classification.Restricted, null, null, AssistantLimitAction.Stop, true, actor, December));
        Assert.Throws<ArgumentException>(() => settings.Update(false, Classification.Internal, null, 0m, AssistantLimitAction.Stop, true, actor, December));
        Assert.Throws<InvalidOperationException>(() => settings.Update(true, Classification.Internal, null, null, AssistantLimitAction.Stop, true, actor, December));

        settings.BindIdentity(new PrincipalId(Guid.NewGuid()));
        settings.Update(true, Classification.Confidential, 12.345m, null, AssistantLimitAction.Warn, false, actor, December);
        Assert.True(settings.Enabled);
        Assert.Equal(12.35m, settings.MonthlyBudgetUsd);
        Assert.Equal(12.35m, settings.EffectiveMonthlyBudgetUsd);
    }
}
