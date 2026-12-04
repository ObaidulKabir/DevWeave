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
        Provider = "anthropic",
        Model = "claude-sonnet-5",
        Secondary = new AssistantSecondaryOptions { Provider = "openai", Model = "gpt-4o-mini" },
        RateCards =
        [
            new AssistantRateCard { Provider = "anthropic", Model = "claude-sonnet-5", EffectiveFrom = December, InputPerMillion = 2m, OutputPerMillion = 10m, CacheWritePerMillion = 2.5m, CacheReadPerMillion = 0.2m },
            new AssistantRateCard { Provider = "anthropic", Model = "claude-sonnet-5", EffectiveFrom = December.AddMonths(2), InputPerMillion = 1m, OutputPerMillion = 5m, CacheWritePerMillion = 1.25m, CacheReadPerMillion = 0.1m },
            new AssistantRateCard { Provider = "openai", Model = "gpt-4o-mini", EffectiveFrom = December, InputPerMillion = 0.15m, OutputPerMillion = 0.60m, CacheWritePerMillion = 0.15m, CacheReadPerMillion = 0.075m },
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
        var price = AssistantPricing.Price(Options(), "anthropic", "claude-sonnet-5", new AssistantTokenUsage(1000, 100, 200, 300), December.AddDays(3));

        Assert.Equal(0.00356m, price.ProviderCostUsd);
        Assert.Equal(0.003916m, price.BilledUsd);
        Assert.Equal(0.10m, price.MarginRate);
        Assert.Equal("anthropic/claude-sonnet-5@2026-12-01", price.RateCard);
    }

    [Fact]
    public void A_price_change_applies_from_its_date_and_never_reprices_earlier_calls()
    {
        var usage = new AssistantTokenUsage(1_000_000, 0, 0, 0);

        Assert.Equal(2m, AssistantPricing.Price(Options(), "anthropic", "claude-sonnet-5", usage, December.AddMonths(2).AddSeconds(-1)).ProviderCostUsd);
        Assert.Equal(1m, AssistantPricing.Price(Options(), "anthropic", "claude-sonnet-5", usage, December.AddMonths(2)).ProviderCostUsd);
        Assert.Equal(0.15m, AssistantPricing.Price(Options(), "anthropic", "claude-sonnet-5", usage, December.AddMonths(3)).MarginRate);
    }

    [Fact]
    public void A_second_provider_is_priced_independently_of_the_primary()
    {
        // 1,000,000 input tokens on gpt-4o-mini: $0.15/MTok, so exactly $0.15 - a different rate card from Anthropic's
        // even though both are configured for the same point in time.
        var usage = new AssistantTokenUsage(1_000_000, 0, 0, 0);
        var price = AssistantPricing.Price(Options(), "openai", "gpt-4o-mini", usage, December);

        Assert.Equal(0.15m, price.ProviderCostUsd);
        Assert.Equal("openai/gpt-4o-mini@2026-12-01", price.RateCard);
    }

    [Fact]
    public void A_model_name_that_matches_the_wrong_provider_is_not_priced()
    {
        // Proves the lookup actually keys on (provider, model) together, not on the model string alone: asking for
        // "claude-sonnet-5" under "openai" must not silently fall back to Anthropic's card for that model name.
        Assert.Throws<AssistantPricingException>(() =>
            AssistantPricing.Price(Options(), "openai", "claude-sonnet-5", new AssistantTokenUsage(1, 1, 0, 0), December));
    }

    [Fact]
    public void A_model_or_date_without_a_price_is_refused_rather_than_billed_at_zero()
    {
        Assert.Throws<AssistantPricingException>(() =>
            AssistantPricing.Price(Options(), "anthropic", "claude-sonnet-5-5", new AssistantTokenUsage(1, 1, 0, 0), December));
        Assert.Throws<AssistantPricingException>(() =>
            AssistantPricing.Price(Options(), "anthropic", "claude-sonnet-5", new AssistantTokenUsage(1, 1, 0, 0), December.AddDays(-1)));
    }

    [Fact]
    public void A_rate_card_omitting_provider_in_configuration_defaults_to_anthropic()
    {
        // appsettings.json written before DevWeave had a second provider has no "Provider" key on its rate card;
        // config binding leaves the class's own default untouched, so it must still resolve as Anthropic's.
        var options = new AssistantOptions
        {
            Model = "claude-sonnet-5",
            RateCards = [new AssistantRateCard { Model = "claude-sonnet-5", EffectiveFrom = December, InputPerMillion = 2m, OutputPerMillion = 10m, CacheWritePerMillion = 2.5m, CacheReadPerMillion = 0.2m }],
            Margins = [new AssistantMargin { EffectiveFrom = December, Rate = 0.10m }],
        };

        var card = AssistantPricing.RateCardFor(options, "anthropic", "claude-sonnet-5", December);
        Assert.Equal("anthropic", card.Provider);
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
