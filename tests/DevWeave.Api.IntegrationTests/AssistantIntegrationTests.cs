using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevWeave.Application.Assistant;
using DevWeave.Domain.Assistant;
using DevWeave.Domain.Identity;
using DevWeave.Infrastructure.Assistant;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// The DevWeave assistant foundation: workspace settings, the one metered path to the model, spending limits, and
/// automatic failover from the primary provider to the configured secondary. Both gateways are fakes (see
/// <see cref="FakeAssistantModel"/>/<see cref="FakeSecondaryAssistantModel"/>), so these tests never call a real
/// provider, composed behind a real <see cref="FallbackAssistantModel"/> exactly as the live API wires them.
/// </summary>
public sealed class AssistantIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;
    private readonly FakeAssistantModel _model;
    private readonly FakeSecondaryAssistantModel _secondary;

    public AssistantIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
        _model = factory.Services.GetRequiredService<FakeAssistantModel>();
        _secondary = factory.Services.GetRequiredService<FakeSecondaryAssistantModel>();
        _model.Reset();
        _secondary.Reset();
    }

    private sealed record Seed(Tenant Tenant, Principal Owner, Principal Member);

    private async Task<Seed> SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var tenant = Tenant.Create($"Assistant {Guid.NewGuid():N}");
        var owner = Principal.Create(tenant.Id, $"owner-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var member = Principal.Create(tenant.Id, $"member-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var ownerMembership = Membership.Invite(tenant.Id, owner.Id, MembershipRole.Owner);
        ownerMembership.Activate();
        var memberMembership = Membership.Invite(tenant.Id, member.Id, MembershipRole.Member);
        memberMembership.Activate();
        db.AddRange(tenant, owner, member, ownerMembership, memberMembership);
        await db.SaveChangesAsync();
        return new Seed(tenant, owner, member);
    }

    private static string Path(Seed seed, string rest) => $"/tenants/{seed.Tenant.Id.Value}/assistant/{rest}";

    private static object Settings(bool enabled = true, string classification = "Internal", decimal? budget = null,
        decimal? daily = null, string atLimit = "Stop", bool secondApprover = true) => new
        {
            enabled,
            maxClassification = classification,
            monthlyBudgetUsd = budget,
            dailyLimitPerPersonUsd = daily,
            atLimit,
            requireSecondApprover = secondApprover,
        };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Records spend directly, standing in for earlier calls this month.</summary>
    private async Task SpendAsync(Seed seed, Principal person, decimal billed)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var now = DateTimeOffset.UtcNow;
        db.Add(AssistantUsageRecord.Record(seed.Tenant.Id, null, person.Id, "explain", "anthropic", "claude-sonnet-5", 1, 1, 0, 0,
            decimal.Round(billed / 1.1m, 6), billed, 0.10m, "anthropic/claude-sonnet-5@2026-12-01", AssistantOutcome.Succeeded, now, now));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_assistant_starts_off_and_only_an_owner_or_admin_can_change_it()
    {
        var seed = await SeedAsync();
        using var member = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Member.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);

        // Every member can see the settings: off, Internal, the default $20 cap, stop at the limit, second approver on,
        // and the configured providers (a read-only, ops-level fact, not something a tenant sets).
        var defaults = await JsonAsync(await member.GetAsync(Path(seed, "settings")), HttpStatusCode.OK);
        Assert.False(defaults.GetProperty("enabled").GetBoolean());
        Assert.Equal("DevWeave assistant", defaults.GetProperty("name").GetString());
        Assert.Equal("anthropic", defaults.GetProperty("provider").GetString());
        Assert.Equal("claude-sonnet-5", defaults.GetProperty("model").GetString());
        Assert.Equal("openai", defaults.GetProperty("secondaryProvider").GetString());
        Assert.Equal("gpt-4o-mini", defaults.GetProperty("secondaryModel").GetString());
        Assert.Equal("Internal", defaults.GetProperty("maxClassification").GetString());
        Assert.Equal(20m, defaults.GetProperty("effectiveMonthlyBudgetUsd").GetDecimal());
        Assert.Equal(JsonValueKind.Null, defaults.GetProperty("monthlyBudgetUsd").ValueKind);
        Assert.Equal("Stop", defaults.GetProperty("atLimit").GetString());
        Assert.True(defaults.GetProperty("requireSecondApprover").GetBoolean());
        Assert.Equal(0.10m, defaults.GetProperty("marginRate").GetDecimal());
        Assert.False(defaults.GetProperty("canManage").GetBoolean());

        // A member cannot change them; an owner can, within the rules.
        await JsonAsync(await member.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.Forbidden);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(classification: "Restricted")), HttpStatusCode.BadRequest);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(budget: -1)), HttpStatusCode.BadRequest);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(atLimit: "Maybe")), HttpStatusCode.BadRequest);

        var enabled = await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(budget: 50m)), HttpStatusCode.OK);
        Assert.True(enabled.GetProperty("enabled").GetBoolean());
        Assert.Equal(50m, enabled.GetProperty("effectiveMonthlyBudgetUsd").GetDecimal());
        Assert.True(enabled.GetProperty("canManage").GetBoolean());

        // Turning it on gave the assistant its own non-agent identity, and the change is audited.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var stored = await db.AssistantSettings.SingleAsync(s => s.TenantId == seed.Tenant.Id);
        var identity = await db.Principals.SingleAsync(p => p.Id == stored.AssistantPrincipalId);
        Assert.Equal(PrincipalType.ServiceAccount, identity.Type);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.settings.updated"));

        // Turning it off and on again keeps the same identity.
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(enabled: false)), HttpStatusCode.OK);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.OK);
        using var again = _factory.Services.CreateScope();
        var reread = await again.ServiceProvider.GetRequiredService<DevWeaveDbContext>().AssistantSettings
            .SingleAsync(s => s.TenantId == seed.Tenant.Id);
        Assert.Equal(stored.AssistantPrincipalId, reread.AssistantPrincipalId);
    }

    [Fact]
    public async Task Each_call_records_the_provider_cost_and_bills_cost_plus_ten_percent()
    {
        var seed = await SeedAsync();
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var member = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Member.Id.Value);

        // While it is off nothing is sent anywhere.
        var off = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.Conflict);
        Assert.Equal("disabled", off.GetProperty("kind").GetString());
        Assert.Equal(0, _model.Calls);

        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.OK);
        await JsonAsync(await member.PostAsync(Path(seed, "test"), null), HttpStatusCode.Forbidden);

        // 1,000 input, 100 output, 200 cache-write and 300 cache-read tokens on Sonnet 5:
        // 1000×$2 + 100×$10 + 200×$2.50 + 300×$0.20 per million = $0.00356, billed at $0.003916.
        _model.NextUsage = new AssistantTokenUsage(1000, 100, 200, 300);
        var result = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.OK);
        Assert.Equal("The DevWeave assistant is working.", result.GetProperty("reply").GetString());
        Assert.Equal("anthropic", result.GetProperty("provider").GetString());
        Assert.Equal("claude-sonnet-5", result.GetProperty("model").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("failedOverFrom").ValueKind);
        Assert.Equal(0.00356m, result.GetProperty("providerCostUsd").GetDecimal());
        Assert.Equal(0.003916m, result.GetProperty("billedUsd").GetDecimal());
        Assert.Equal("low", _model.LastRequest!.Effort);
        Assert.Equal(0, _secondary.Calls); // the primary answered, so the fallback was never touched

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var record = await db.AssistantUsage.SingleAsync(r => r.TenantId == seed.Tenant.Id);
            Assert.Equal(seed.Owner.Id, record.RequestedBy);
            Assert.Equal("connection-test", record.Purpose);
            Assert.Equal("anthropic", record.Provider);
            Assert.Null(record.FailedOverFrom);
            Assert.Equal(0.00356m, record.ProviderCostUsd);
            Assert.Equal(0.003916m, record.BilledUsd);
            Assert.Equal(0.10m, record.MarginRate);
            Assert.Equal("anthropic/claude-sonnet-5@2026-12-01", record.RateCard);
            Assert.Equal(AssistantOutcome.Succeeded, record.Outcome);

            var meters = await db.UsageObservations.Where(o => o.TenantId == seed.Tenant.Id).ToListAsync();
            Assert.Equal(1600m, Assert.Single(meters, o => o.Meter == AssistantService.UsageMeterTokens).Quantity);
            // The shared ledger holds micro-dollars, so nothing is lost to its four decimal places.
            Assert.Equal(3916m, Assert.Single(meters, o => o.Meter == AssistantService.UsageMeterBilled).Quantity);
            Assert.All(meters, o => Assert.Equal("DevWeaveManaged", o.ExecutionMode));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.call.completed"));
        }

        // The month's usage is for admins, with both amounts, including by provider.
        var usage = await JsonAsync(await owner.GetAsync(Path(seed, "usage")), HttpStatusCode.OK);
        Assert.Equal(1, usage.GetProperty("calls").GetInt32());
        Assert.Equal(0.00356m, usage.GetProperty("providerCostUsd").GetDecimal());
        Assert.Equal(0.003916m, usage.GetProperty("billedUsd").GetDecimal());
        Assert.Equal("connection-test", Assert.Single(usage.GetProperty("byPurpose").EnumerateArray()).GetProperty("key").GetString());
        Assert.Equal("anthropic", Assert.Single(usage.GetProperty("byProvider").EnumerateArray()).GetProperty("key").GetString());
        await JsonAsync(await member.GetAsync(Path(seed, "usage")), HttpStatusCode.Forbidden);
        await JsonAsync(await owner.GetAsync(Path(seed, "usage?month=not-a-month")), HttpStatusCode.BadRequest);

        var settings = await JsonAsync(await member.GetAsync(Path(seed, "settings")), HttpStatusCode.OK);
        Assert.Equal(0.003916m, settings.GetProperty("billedThisMonthUsd").GetDecimal());
    }

    [Fact]
    public async Task A_spent_budget_stops_calls_or_warns_as_the_workspace_chose()
    {
        var seed = await SeedAsync();
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(budget: 1m)), HttpStatusCode.OK);
        await SpendAsync(seed, seed.Member, 1m);

        // Stop: refused before the model is called.
        var stopped = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.TooManyRequests);
        Assert.Equal("limit", stopped.GetProperty("kind").GetString());
        Assert.Contains("$1.00", stopped.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, _model.Calls);

        // Warn: it answers and says the budget is passed.
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(budget: 1m, atLimit: "Warn")), HttpStatusCode.OK);
        var warned = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.OK);
        Assert.Contains("budget", warned.GetProperty("warning").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, _model.Calls);

        // A per-person daily limit stops one person without touching the workspace budget.
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings(budget: 100m, daily: 0.5m)), HttpStatusCode.OK);
        await SpendAsync(seed, seed.Owner, 0.6m);
        var daily = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.TooManyRequests);
        Assert.Contains("daily", daily.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, _model.Calls);
    }

    [Fact]
    public async Task A_refusal_from_the_primary_is_billed_but_not_shown_as_an_answer()
    {
        var seed = await SeedAsync();
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.OK);

        // A declined request is a normal, successful call (the model just said no) - never a provider failure, so it
        // never triggers a failover to the secondary.
        _model.NextStopReason = "refusal";
        var refused = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.OK);
        Assert.Equal("Refused", refused.GetProperty("outcome").GetString());
        Assert.Equal("anthropic", refused.GetProperty("provider").GetString());
        Assert.Equal("The model declined to answer this request.", refused.GetProperty("reply").GetString());
        Assert.Equal(0, _secondary.Calls);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.Equal(AssistantOutcome.Refused, (await db.AssistantUsage.SingleAsync(r => r.TenantId == seed.Tenant.Id)).Outcome);
    }

    [Fact]
    public async Task A_failed_primary_falls_over_to_the_secondary_provider_and_is_billed_as_it()
    {
        var seed = await SeedAsync();
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.OK);

        // The primary is out of credit (exactly what prompted this feature); the secondary is healthy.
        _model.NextFailure = new AssistantProviderException(AssistantProviderFailure.Rejected,
            "The model provider refused the request: Your credit balance is too low.");
        _secondary.NextUsage = new AssistantTokenUsage(2000, 200, 0, 500);

        // No error reaches the caller at all: the fallback answered, so the connection test simply succeeds.
        var result = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.OK);
        Assert.Equal("anthropic", _model.ProviderName);
        Assert.Equal(1, _model.Calls);
        Assert.Equal(1, _secondary.Calls);
        Assert.Equal("openai", result.GetProperty("provider").GetString());
        Assert.Equal("gpt-4o-mini", result.GetProperty("model").GetString());
        Assert.Contains("anthropic", result.GetProperty("failedOverFrom").GetString(), StringComparison.Ordinal);
        Assert.Contains("credit balance", result.GetProperty("failedOverFrom").GetString(), StringComparison.Ordinal);

        // 2,000 input, 200 output, 500 cached-read tokens on gpt-4o-mini:
        // 2000×$0.15 + 200×$0.60 + 500×$0.075 per million = $0.0004575, rounded to $0.000458, billed at $0.000503.
        Assert.Equal(0.000458m, result.GetProperty("providerCostUsd").GetDecimal());
        Assert.Equal(0.000503m, result.GetProperty("billedUsd").GetDecimal());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var record = await db.AssistantUsage.SingleAsync(r => r.TenantId == seed.Tenant.Id);
        Assert.Equal("openai", record.Provider);
        Assert.Equal("gpt-4o-mini", record.Model);
        Assert.Equal("openai/gpt-4o-mini@2026-12-01", record.RateCard);
        Assert.NotNull(record.FailedOverFrom);
        Assert.Contains("anthropic", record.FailedOverFrom, StringComparison.Ordinal);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.call.completed"));
        Assert.False(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.call.failed"));
    }

    [Fact]
    public async Task When_both_providers_fail_the_error_names_both_and_nothing_is_billed()
    {
        var seed = await SeedAsync();
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.OK);

        _model.NextFailure = new AssistantProviderException(AssistantProviderFailure.RateLimited, "The model provider is busy.");
        _secondary.NextFailure = new AssistantProviderException(AssistantProviderFailure.Unavailable, "The fallback model provider could not be reached.");

        var failed = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.ServiceUnavailable);
        Assert.Equal("provider-unavailable", failed.GetProperty("kind").GetString());
        Assert.Contains("anthropic", failed.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Contains("openai", failed.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, _model.Calls);
        Assert.Equal(1, _secondary.Calls);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.False(await db.AssistantUsage.AnyAsync(r => r.TenantId == seed.Tenant.Id));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.call.failed"));
    }

    [Fact]
    public async Task Without_a_provider_key_the_gateway_refuses_instead_of_calling_out()
    {
        var anthropic = new AnthropicAssistantModel(apiKey: null, model: "claude-sonnet-5");
        var anthropicFailure = await Assert.ThrowsAsync<AssistantProviderException>(() => anthropic.CompleteAsync(
            new AssistantModelRequest("system", [new AssistantMessage(AssistantMessageRole.User, "hello")], 16)));
        Assert.Equal(AssistantProviderFailure.NotConfigured, anthropicFailure.Failure);

        var openAi = new OpenAiAssistantModel(apiKey: null, model: "gpt-4o-mini");
        var openAiFailure = await Assert.ThrowsAsync<AssistantProviderException>(() => openAi.CompleteAsync(
            new AssistantModelRequest("system", [new AssistantMessage(AssistantMessageRole.User, "hello")], 16)));
        Assert.Equal(AssistantProviderFailure.NotConfigured, openAiFailure.Failure);
    }
}
