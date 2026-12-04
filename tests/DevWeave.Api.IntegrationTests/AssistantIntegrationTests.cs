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
/// The DevWeave assistant foundation: workspace settings, the one metered path to the model, and spending limits.
/// The model is a fake (see <see cref="FakeAssistantModel"/>), so these tests never call the provider.
/// </summary>
public sealed class AssistantIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;
    private readonly FakeAssistantModel _model;

    public AssistantIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
        _model = factory.Services.GetRequiredService<FakeAssistantModel>();
        _model.Reset();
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
        db.Add(AssistantUsageRecord.Record(seed.Tenant.Id, null, person.Id, "explain", "claude-sonnet-5", 1, 1, 0, 0,
            decimal.Round(billed / 1.1m, 6), billed, 0.10m, "claude-sonnet-5@2026-12-01", AssistantOutcome.Succeeded, now, now));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_assistant_starts_off_and_only_an_owner_or_admin_can_change_it()
    {
        var seed = await SeedAsync();
        using var member = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Member.Id.Value);
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);

        // Every member can see the settings: off, Internal, the default $20 cap, stop at the limit, second approver on.
        var defaults = await JsonAsync(await member.GetAsync(Path(seed, "settings")), HttpStatusCode.OK);
        Assert.False(defaults.GetProperty("enabled").GetBoolean());
        Assert.Equal("DevWeave assistant", defaults.GetProperty("name").GetString());
        Assert.Equal("claude-sonnet-5", defaults.GetProperty("model").GetString());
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
        Assert.Equal(0.00356m, result.GetProperty("providerCostUsd").GetDecimal());
        Assert.Equal(0.003916m, result.GetProperty("billedUsd").GetDecimal());
        Assert.Equal("claude-sonnet-5", _model.LastRequest!.Model);
        Assert.Equal("low", _model.LastRequest.Effort);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var record = await db.AssistantUsage.SingleAsync(r => r.TenantId == seed.Tenant.Id);
            Assert.Equal(seed.Owner.Id, record.RequestedBy);
            Assert.Equal("connection-test", record.Purpose);
            Assert.Equal(0.00356m, record.ProviderCostUsd);
            Assert.Equal(0.003916m, record.BilledUsd);
            Assert.Equal(0.10m, record.MarginRate);
            Assert.Equal("claude-sonnet-5@2026-12-01", record.RateCard);
            Assert.Equal(AssistantOutcome.Succeeded, record.Outcome);

            var meters = await db.UsageObservations.Where(o => o.TenantId == seed.Tenant.Id).ToListAsync();
            Assert.Equal(1600m, Assert.Single(meters, o => o.Meter == AssistantService.UsageMeterTokens).Quantity);
            // The shared ledger holds micro-dollars, so nothing is lost to its four decimal places.
            Assert.Equal(3916m, Assert.Single(meters, o => o.Meter == AssistantService.UsageMeterBilled).Quantity);
            Assert.All(meters, o => Assert.Equal("DevWeaveManaged", o.ExecutionMode));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.call.completed"));
        }

        // The month's usage is for admins, with both amounts.
        var usage = await JsonAsync(await owner.GetAsync(Path(seed, "usage")), HttpStatusCode.OK);
        Assert.Equal(1, usage.GetProperty("calls").GetInt32());
        Assert.Equal(0.00356m, usage.GetProperty("providerCostUsd").GetDecimal());
        Assert.Equal(0.003916m, usage.GetProperty("billedUsd").GetDecimal());
        Assert.Equal("connection-test", Assert.Single(usage.GetProperty("byPurpose").EnumerateArray()).GetProperty("key").GetString());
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
    public async Task A_provider_failure_is_reported_and_audited_and_nothing_is_billed()
    {
        var seed = await SeedAsync();
        using var owner = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        await JsonAsync(await owner.PutAsJsonAsync(Path(seed, "settings"), Settings()), HttpStatusCode.OK);

        _model.NextFailure = new AssistantProviderException(AssistantProviderFailure.RateLimited, "The model provider is busy. Try again in a moment.");
        var busy = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.TooManyRequests);
        Assert.Equal("provider-ratelimited", busy.GetProperty("kind").GetString());

        // A refusal is billed (the tokens were used) but is not shown as an answer.
        _model.NextFailure = null;
        _model.NextStopReason = "refusal";
        var refused = await JsonAsync(await owner.PostAsync(Path(seed, "test"), null), HttpStatusCode.OK);
        Assert.Equal("Refused", refused.GetProperty("outcome").GetString());
        Assert.Equal("The model declined to answer this request.", refused.GetProperty("reply").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.TenantId == seed.Tenant.Id && a.Action == "assistant.call.failed"));
        Assert.Equal(AssistantOutcome.Refused, (await db.AssistantUsage.SingleAsync(r => r.TenantId == seed.Tenant.Id)).Outcome);
    }

    [Fact]
    public async Task Without_a_provider_key_the_gateway_refuses_instead_of_calling_out()
    {
        var gateway = new AnthropicAssistantModel(apiKey: null);
        var failure = await Assert.ThrowsAsync<AssistantProviderException>(() => gateway.CompleteAsync(new AssistantModelRequest(
            "claude-sonnet-5", "system", [new AssistantMessage(AssistantMessageRole.User, "hello")], 16)));
        Assert.Equal(AssistantProviderFailure.NotConfigured, failure.Failure);
    }
}
