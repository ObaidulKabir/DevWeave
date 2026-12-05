using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Agents;
using DevWeave.Domain.Assistant;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Commercial;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Assistant;

/// <summary>Settings as a workspace member sees them, with what has been spent this month. The secondary fields are
/// read-only: whether a fallback provider is configured at all is an operations decision, not a per-tenant one.</summary>
public sealed record AssistantSettingsView(
    bool Enabled,
    string Provider,
    string Model,
    string? SecondaryProvider,
    string? SecondaryModel,
    Classification MaxClassification,
    decimal? MonthlyBudgetUsd,
    decimal EffectiveMonthlyBudgetUsd,
    decimal? DailyLimitPerPersonUsd,
    AssistantLimitAction AtLimit,
    bool RequireSecondApprover,
    decimal MarginRate,
    decimal BilledThisMonthUsd,
    bool CanManage,
    DateTimeOffset? UpdatedAt,
    PrincipalId? AssistantPrincipalId);

public sealed record AssistantSettingsChange(
    bool Enabled,
    Classification MaxClassification,
    decimal? MonthlyBudgetUsd,
    decimal? DailyLimitPerPersonUsd,
    AssistantLimitAction AtLimit,
    bool RequireSecondApprover);

public sealed record AssistantRunResult(
    string Text,
    string Provider,
    string Model,
    AssistantOutcome Outcome,
    AssistantTokenUsage Usage,
    decimal ProviderCostUsd,
    decimal BilledUsd,
    string? Warning,
    string? FailedOverFrom);

public sealed record AssistantUsageLine(string Key, int Calls, long Tokens, decimal ProviderCostUsd, decimal BilledUsd);

public sealed record AssistantUsageSummary(
    DateTimeOffset From,
    DateTimeOffset To,
    int Calls,
    decimal ProviderCostUsd,
    decimal BilledUsd,
    decimal EffectiveMonthlyBudgetUsd,
    IReadOnlyList<AssistantUsageLine> ByPerson,
    IReadOnlyList<AssistantUsageLine> ByProject,
    IReadOnlyList<AssistantUsageLine> ByPurpose,
    IReadOnlyList<AssistantUsageLine> ByProvider);

/// <summary>Refused because the workspace or the person reached a spending limit set to stop.</summary>
public sealed class AssistantLimitReachedException(string message) : Exception(message);

/// <summary>Refused because the assistant is turned off for the workspace.</summary>
public sealed class AssistantDisabledException(string message) : Exception(message);

/// <summary>
/// The DevWeave assistant's foundation: workspace settings, the spending limits, and the one path every model call
/// takes, which checks the settings and limits first and records cost, billing and audit after. <paramref name="model"/>
/// may itself be a <see cref="FallbackAssistantModel"/> composing more than one provider; this service never assumes
/// which one actually answers, pricing and billing whichever <see cref="AssistantModelResult"/> comes back. Later
/// modes (explain, check, improve) call <see cref="RunAsync"/> rather than the model directly.
/// </summary>
public sealed class AssistantService(
    IAssistantRepository repository,
    IAssistantModel model,
    AssistantOptions options,
    IPrincipalRepository principals,
    IMembershipRepository memberships,
    ICommercialRepository commercial,
    IAuditRepository audit,
    IUnitOfWork uow,
    TimeProvider clock)
{
    public const string ResourceType = "AssistantSettings";
    public const string UsageMeterTokens = "assistant.tokens";
    /// <summary>
    /// Billed amount in millionths of a dollar. The shared usage ledger keeps four decimal places, which would cut a
    /// typical $0.003916 call to $0.0039; whole micro-dollars lose nothing. The exact amount in dollars stays on the
    /// assistant usage record.
    /// </summary>
    public const string UsageMeterBilled = "assistant.billed_microusd";
    public const string ExecutionMode = nameof(ExecutionLocation.DevWeaveManaged);
    private const string IdentityEmail = "devweave-assistant@assistant.devweave.internal";

    public async Task<AssistantSettingsView> GetSettingsAsync(TenantId tenant, PrincipalId actor, CancellationToken ct = default)
    {
        var canManage = await EnsureMemberAsync(tenant, actor, ct);
        var settings = await repository.GetSettingsAsync(tenant, ct) ?? AssistantSettings.Default(tenant);
        return await ViewAsync(settings, canManage, ct);
    }

    /// <summary>Only a tenant Owner or Admin changes the settings. Turning it on the first time creates its identity.</summary>
    public async Task<AssistantSettingsView> UpdateSettingsAsync(TenantId tenant, PrincipalId actor, AssistantSettingsChange change,
        CancellationToken ct = default)
    {
        await AgentAuthority.EnsureHumanAdminAsync(principals, memberships, tenant, actor, "change the DevWeave assistant settings", ct);

        var settings = await repository.GetSettingsAsync(tenant, ct);
        var isNew = settings is null;
        settings ??= AssistantSettings.Default(tenant);
        var before = Snapshot(settings);

        if (change.Enabled && settings.AssistantPrincipalId is null)
        {
            var identity = Principal.Create(tenant, IdentityEmail, PrincipalType.ServiceAccount);
            await principals.AddAsync(identity, ct);
            settings.BindIdentity(identity.Id);
        }

        settings.Update(change.Enabled, change.MaxClassification, change.MonthlyBudgetUsd, change.DailyLimitPerPersonUsd,
            change.AtLimit, change.RequireSecondApprover, actor, clock.GetUtcNow());
        if (isNew)
            await repository.AddSettingsAsync(settings, ct);

        await audit.AddAsync(AuditRecord.Record(tenant, actor, "assistant.settings.updated", ResourceType, tenant.Value.ToString(),
            JsonSerializer.Serialize(new { before, after = Snapshot(settings) }), correlationId: null), ct);
        await uow.SaveChangesAsync(ct);
        return await ViewAsync(settings, canManage: true, ct);
    }

    /// <summary>
    /// An admin's check that the assistant works end to end: one very small call through the real path, so it is
    /// priced, billed and audited like any other. It costs a fraction of a cent.
    /// </summary>
    public async Task<AssistantRunResult> TestAsync(TenantId tenant, PrincipalId actor, CancellationToken ct = default)
    {
        await AgentAuthority.EnsureHumanAdminAsync(principals, memberships, tenant, actor, "test the DevWeave assistant", ct);
        return await RunAsync(tenant, null, actor, "connection-test",
            "You are the DevWeave assistant. This is a connection check from a workspace administrator.",
            [new AssistantMessage(AssistantMessageRole.User, "Reply with exactly: The DevWeave assistant is working.")],
            maxTokens: 256, effort: "low", ct);
    }

    /// <summary>
    /// The single path to the model. Refuses when the assistant is off or a stop limit is reached, prices the call
    /// before making it (so a provider nobody has priced is never called, primary or fallback), and records usage,
    /// billing and audit afterwards against whichever provider actually answered.
    /// </summary>
    public async Task<AssistantRunResult> RunAsync(TenantId tenant, ProjectId? project, PrincipalId requestedBy, string purpose,
        string system, IReadOnlyList<AssistantMessage> messages, int maxTokens, string? effort, CancellationToken ct = default)
    {
        var settings = await repository.GetSettingsAsync(tenant, ct);
        if (settings is not { Enabled: true })
            throw new AssistantDisabledException("The DevWeave assistant is turned off for this workspace. An Owner or Admin can turn it on in Settings.");

        var started = clock.GetUtcNow();
        // Fail before spending anything if either the primary or a configured fallback cannot be billed.
        AssistantPricing.RateCardFor(options, options.Provider, options.Model, started);
        if (options.Secondary is { IsConfigured: true } secondary)
            AssistantPricing.RateCardFor(options, secondary.Provider, secondary.Model, started);
        AssistantPricing.MarginFor(options, started);

        var warning = await CheckLimitsAsync(tenant, requestedBy, settings, started, ct);

        AssistantModelResult result;
        try
        {
            result = await model.CompleteAsync(new AssistantModelRequest(system, messages, maxTokens, effort), ct);
        }
        catch (AssistantProviderException ex)
        {
            await audit.AddAsync(AuditRecord.Record(tenant, requestedBy, "assistant.call.failed", ResourceType, tenant.Value.ToString(),
                JsonSerializer.Serialize(new { purpose, failure = ex.Failure.ToString(), reason = ex.Message, projectId = project?.Value }),
                correlationId: null), ct);
            await uow.SaveChangesAsync(ct);
            throw;
        }

        var ended = clock.GetUtcNow();
        var price = AssistantPricing.Price(options, result.Provider, result.Model, result.Usage, started);
        var outcome = result.Refused ? AssistantOutcome.Refused : AssistantOutcome.Succeeded;
        var record = AssistantUsageRecord.Record(tenant, project, requestedBy, purpose, result.Provider, result.Model,
            result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CacheWriteTokens, result.Usage.CacheReadTokens,
            price.ProviderCostUsd, price.BilledUsd, price.MarginRate, price.RateCard, outcome, started, ended, result.FailedOverFrom);
        await repository.AddUsageAsync(record, ct);

        // The general usage ledger, so assistant use shows next to other metered use on the Usage page.
        var tokens = result.Usage.InputTokens + result.Usage.OutputTokens + result.Usage.CacheWriteTokens + result.Usage.CacheReadTokens;
        await commercial.AddUsageObservationAsync(UsageObservation.Record(tenant, project, null, null, ExecutionMode,
            $"{result.Provider}/{result.Model}", UsageMeterTokens, tokens, started, ended, $"assistant:{record.Id.Value:N}:tokens"), ct);
        await commercial.AddUsageObservationAsync(UsageObservation.Record(tenant, project, null, null, ExecutionMode,
            $"{result.Provider}/{result.Model}", UsageMeterBilled, price.BilledUsd * 1_000_000m, started, ended,
            $"assistant:{record.Id.Value:N}:billed"), ct);

        await audit.AddAsync(AuditRecord.Record(tenant, requestedBy, "assistant.call.completed", "AssistantUsageRecord",
            record.Id.Value.ToString(), JsonSerializer.Serialize(new
            {
                purpose,
                provider = result.Provider,
                model = result.Model,
                outcome = outcome.ToString(),
                projectId = project?.Value,
                assistant = settings.AssistantPrincipalId?.Value,
                failedOverFrom = result.FailedOverFrom,
                result.Usage.InputTokens,
                result.Usage.OutputTokens,
                result.Usage.CacheWriteTokens,
                result.Usage.CacheReadTokens,
                price.ProviderCostUsd,
                price.BilledUsd,
                price.MarginRate,
                price.RateCard,
            }), correlationId: null), ct);
        await uow.SaveChangesAsync(ct);

        var text = result.Refused
            ? "The model declined to answer this request."
            : result.Text;
        return new AssistantRunResult(text, result.Provider, result.Model, outcome, result.Usage, price.ProviderCostUsd,
            price.BilledUsd, warning, result.FailedOverFrom);
    }

    /// <summary>Admins see the month's usage: what it cost the platform, what the tenant is billed, by whom, and
    /// which provider actually served each call.</summary>
    public async Task<AssistantUsageSummary> GetUsageAsync(TenantId tenant, PrincipalId actor, int year, int month,
        CancellationToken ct = default)
    {
        await AgentAuthority.EnsureHumanAdminAsync(principals, memberships, tenant, actor, "see DevWeave assistant usage", ct);
        if (month is < 1 or > 12 || year is < 2000 or > 2200)
            throw new ArgumentException("Choose a month between 1 and 12 and a valid year.");

        var from = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddMonths(1);
        var records = await repository.ListUsageAsync(tenant, from, to, ct);
        var settings = await repository.GetSettingsAsync(tenant, ct) ?? AssistantSettings.Default(tenant);

        IReadOnlyList<AssistantUsageLine> By(Func<AssistantUsageRecord, string> key) =>
            records.GroupBy(key)
                .Select(g => new AssistantUsageLine(g.Key, g.Count(),
                    g.Sum(r => r.InputTokens + r.OutputTokens + r.CacheWriteTokens + r.CacheReadTokens),
                    g.Sum(r => r.ProviderCostUsd), g.Sum(r => r.BilledUsd)))
                .OrderByDescending(line => line.BilledUsd)
                .ToArray();

        return new AssistantUsageSummary(from, to, records.Count, records.Sum(r => r.ProviderCostUsd), records.Sum(r => r.BilledUsd),
            settings.EffectiveMonthlyBudgetUsd,
            By(r => r.RequestedBy.Value.ToString()),
            By(r => r.ProjectId?.Value.ToString() ?? ""),
            By(r => r.Purpose),
            By(r => r.Provider));
    }

    /// <summary>Returns a warning when a limit set to warn is passed; throws when a limit set to stop is reached.</summary>
    private async Task<string?> CheckLimitsAsync(TenantId tenant, PrincipalId person, AssistantSettings settings,
        DateTimeOffset now, CancellationToken ct)
    {
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var monthSpent = await repository.SumBilledAsync(tenant, monthStart, monthStart.AddMonths(1), null, ct);
        string? warning = null;

        if (monthSpent >= settings.EffectiveMonthlyBudgetUsd)
        {
            var message = $"This month's assistant budget (${settings.EffectiveMonthlyBudgetUsd:0.00}) is used.";
            if (settings.AtLimit == AssistantLimitAction.Stop)
                throw new AssistantLimitReachedException($"{message} Ask an Owner or Admin to raise it, or send the question to the designing agent.");
            warning = $"{message} The assistant keeps answering because the workspace is set to warn.";
        }

        if (settings.DailyLimitPerPersonUsd is { } daily)
        {
            var dayStart = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
            var daySpent = await repository.SumBilledAsync(tenant, dayStart, dayStart.AddDays(1), person, ct);
            if (daySpent >= daily)
            {
                var message = $"Your daily assistant limit (${daily:0.00}) is used.";
                if (settings.AtLimit == AssistantLimitAction.Stop)
                    throw new AssistantLimitReachedException($"{message} It resets at midnight UTC.");
                warning ??= $"{message} The assistant keeps answering because the workspace is set to warn.";
            }
        }

        return warning;
    }

    private async Task<AssistantSettingsView> ViewAsync(AssistantSettings settings, bool canManage, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var spent = await repository.SumBilledAsync(settings.TenantId, monthStart, monthStart.AddMonths(1), null, ct);
        decimal margin;
        try { margin = AssistantPricing.MarginFor(options, now); }
        catch (AssistantPricingException) { margin = 0; }
        var secondary = options.Secondary is { IsConfigured: true } s ? s : null;
        return new AssistantSettingsView(settings.Enabled, options.Provider, options.Model, secondary?.Provider, secondary?.Model,
            settings.MaxClassification, settings.MonthlyBudgetUsd, settings.EffectiveMonthlyBudgetUsd, settings.DailyLimitPerPersonUsd,
            settings.AtLimit, settings.RequireSecondApprover, margin, spent, canManage, settings.UpdatedAt,
            settings.AssistantPrincipalId);
    }

    /// <summary>Any active human member may see the settings; returns whether they may also change them.</summary>
    private async Task<bool> EnsureMemberAsync(TenantId tenant, PrincipalId actor, CancellationToken ct)
    {
        var principal = await principals.GetByIdAsync(tenant, actor, ct);
        if (principal is null || principal.Type != PrincipalType.Human)
            throw new UnauthorizedTenantException("Only people in this workspace can see the assistant settings.");
        var active = (await memberships.ListByPrincipalAsync(tenant, actor, ct)).Where(m => m.Status == MembershipStatus.Active).ToArray();
        if (active.Length == 0)
            throw new UnauthorizedTenantException("Only people in this workspace can see the assistant settings.");
        return active.Any(m => m.Role is MembershipRole.Owner or MembershipRole.Admin);
    }

    private static object Snapshot(AssistantSettings s) => new
    {
        enabled = s.Enabled,
        maxClassification = s.MaxClassification.ToString(),
        monthlyBudgetUsd = s.MonthlyBudgetUsd,
        dailyLimitPerPersonUsd = s.DailyLimitPerPersonUsd,
        atLimit = s.AtLimit.ToString(),
        requireSecondApprover = s.RequireSecondApprover,
    };
}
