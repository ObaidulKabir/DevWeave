namespace DevWeave.Application.Assistant;

/// <summary>
/// The provider's list prices for one (provider, model) pair from a given date, in USD per million tokens. Prices are
/// versioned by effective date so a price change applies from that date and never reprices past usage.
/// </summary>
public sealed class AssistantRateCard
{
    /// <summary>Defaults to "anthropic" so a rate card written before DevWeave had a second provider still matches.</summary>
    public string Provider { get; set; } = "anthropic";
    public string Model { get; set; } = "";
    public DateTimeOffset EffectiveFrom { get; set; }
    public decimal InputPerMillion { get; set; }
    public decimal OutputPerMillion { get; set; }
    /// <summary>Five-minute cache writes, the default cache lifetime. Providers that do not charge extra to write a
    /// cache (for example OpenAI) set this equal to <see cref="InputPerMillion"/>.</summary>
    public decimal CacheWritePerMillion { get; set; }
    public decimal CacheReadPerMillion { get; set; }

    public string Label => $"{Provider}/{Model}@{EffectiveFrom:yyyy-MM-dd}";
}

/// <summary>The margin added to the provider cost from a given date. 0.10 means the tenant pays cost plus 10%. One
/// policy for every provider: the margin is DevWeave's billing choice, not a property of what the call cost.</summary>
public sealed class AssistantMargin
{
    public DateTimeOffset EffectiveFrom { get; set; }
    public decimal Rate { get; set; }
}

/// <summary>The optional fallback gateway: tried only when the primary provider refuses a call for any reason.</summary>
public sealed class AssistantSecondaryOptions
{
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";

    /// <summary>True once an operator has actually named a model to fail over to.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Model);
}

/// <summary>Configuration section "Assistant". Provider API keys are never stored here; they come from the environment.</summary>
public sealed class AssistantOptions
{
    public const string Section = "Assistant";

    public string Provider { get; set; } = "anthropic";
    public string Model { get; set; } = "claude-sonnet-5";
    public AssistantSecondaryOptions? Secondary { get; set; }
    public List<AssistantRateCard> RateCards { get; set; } = [];
    public List<AssistantMargin> Margins { get; set; } = [];
}

/// <summary>Token counts the provider reported for one call.</summary>
public sealed record AssistantTokenUsage(long InputTokens, long OutputTokens, long CacheWriteTokens, long CacheReadTokens);

public sealed record AssistantPrice(decimal ProviderCostUsd, decimal BilledUsd, decimal MarginRate, string RateCard);

public sealed class AssistantPricingException(string message) : Exception(message);

/// <summary>Turns token counts into what the call cost the platform and what the tenant is billed: cost plus the margin.</summary>
public static class AssistantPricing
{
    /// <summary>Amounts are kept to six decimal places per call; rounding to the cent happens on the invoice.</summary>
    public const int Decimals = 6;

    public static AssistantRateCard RateCardFor(AssistantOptions options, string provider, string model, DateTimeOffset at) =>
        options.RateCards
            .Where(card => string.Equals(card.Provider, provider, StringComparison.OrdinalIgnoreCase) &&
                           string.Equals(card.Model, model, StringComparison.Ordinal) && card.EffectiveFrom <= at)
            .OrderByDescending(card => card.EffectiveFrom)
            .FirstOrDefault()
        ?? throw new AssistantPricingException($"There is no price for {provider}/{model} on {at:yyyy-MM-dd}, so it cannot be billed.");

    public static decimal MarginFor(AssistantOptions options, DateTimeOffset at) =>
        options.Margins
            .Where(margin => margin.EffectiveFrom <= at)
            .OrderByDescending(margin => margin.EffectiveFrom)
            .Select(margin => (decimal?)margin.Rate)
            .FirstOrDefault()
        ?? throw new AssistantPricingException($"There is no billing margin for {at:yyyy-MM-dd}.");

    public static AssistantPrice Price(AssistantOptions options, string provider, string model, AssistantTokenUsage usage, DateTimeOffset at)
    {
        var card = RateCardFor(options, provider, model, at);
        var margin = MarginFor(options, at);
        if (margin < 0)
            throw new AssistantPricingException("The billing margin cannot be negative.");

        var cost = (usage.InputTokens * card.InputPerMillion
                    + usage.OutputTokens * card.OutputPerMillion
                    + usage.CacheWriteTokens * card.CacheWritePerMillion
                    + usage.CacheReadTokens * card.CacheReadPerMillion) / 1_000_000m;
        var providerCost = decimal.Round(cost, Decimals, MidpointRounding.AwayFromZero);
        var billed = decimal.Round(cost * (1 + margin), Decimals, MidpointRounding.AwayFromZero);
        return new AssistantPrice(providerCost, billed, margin, card.Label);
    }
}
