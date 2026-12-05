using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Assistant;
using DevWeave.Domain.Assistant;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// The DevWeave assistant's workspace settings, an admin connection test and the month's usage. People only: the
/// assistant acts for a person, so an agent credential is refused here.
/// </summary>
public static class AssistantEndpoints
{
    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}/assistant")
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapGet("/settings", GetSettingsAsync);
        group.MapPut("/settings", UpdateSettingsAsync);
        group.MapPost("/test", TestAsync);
        group.MapGet("/usage", GetUsageAsync);
        return endpoints;
    }

    private static Task<IResult> GetSettingsAsync(Guid tenantId, HttpContext http, AssistantService service, CancellationToken ct) =>
        ExecuteAsync(() => service.GetSettingsAsync(new TenantId(tenantId), AuthenticatedPrincipal.GetId(http), ct), view => Results.Ok(Map(view)));

    private static Task<IResult> UpdateSettingsAsync(Guid tenantId, UpdateAssistantSettingsRequest request, HttpContext http,
        AssistantService service, CancellationToken ct)
    {
        if (!Enum.TryParse<Classification>(request.MaxClassification, ignoreCase: true, out var classification) ||
            !Enum.IsDefined(classification) || int.TryParse(request.MaxClassification, out _))
            return Task.FromResult(Results.BadRequest(new { error = "maxClassification must be Public, Internal or Confidential." }));
        if (!Enum.TryParse<AssistantLimitAction>(request.AtLimit, ignoreCase: true, out var atLimit) ||
            !Enum.IsDefined(atLimit) || int.TryParse(request.AtLimit, out _))
            return Task.FromResult(Results.BadRequest(new { error = "atLimit must be Warn or Stop." }));

        return ExecuteAsync(() => service.UpdateSettingsAsync(new TenantId(tenantId), AuthenticatedPrincipal.GetId(http),
                new AssistantSettingsChange(request.Enabled, classification, request.MonthlyBudgetUsd, request.DailyLimitPerPersonUsd,
                    atLimit, request.RequireSecondApprover), ct),
            view => Results.Ok(Map(view)));
    }

    private static Task<IResult> TestAsync(Guid tenantId, HttpContext http, AssistantService service, CancellationToken ct) =>
        ExecuteAsync(() => service.TestAsync(new TenantId(tenantId), AuthenticatedPrincipal.GetId(http), ct), result => Results.Ok(new
        {
            reply = result.Text,
            provider = result.Provider,
            model = result.Model,
            outcome = result.Outcome.ToString(),
            inputTokens = result.Usage.InputTokens,
            outputTokens = result.Usage.OutputTokens,
            cacheWriteTokens = result.Usage.CacheWriteTokens,
            cacheReadTokens = result.Usage.CacheReadTokens,
            providerCostUsd = result.ProviderCostUsd,
            billedUsd = result.BilledUsd,
            warning = result.Warning,
            failedOverFrom = result.FailedOverFrom,
        }));

    private static Task<IResult> GetUsageAsync(Guid tenantId, string? month, HttpContext http, AssistantService service,
        TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var (year, monthNumber) = (now.Year, now.Month);
        if (!string.IsNullOrWhiteSpace(month))
        {
            var parts = month.Split('-');
            if (parts.Length != 2 || !int.TryParse(parts[0], out year) || !int.TryParse(parts[1], out monthNumber))
                return Task.FromResult(Results.BadRequest(new { error = "month must look like 2026-12." }));
        }

        return ExecuteAsync(() => service.GetUsageAsync(new TenantId(tenantId), AuthenticatedPrincipal.GetId(http), year, monthNumber, ct),
            summary => Results.Ok(new
            {
                from = summary.From,
                to = summary.To,
                calls = summary.Calls,
                providerCostUsd = summary.ProviderCostUsd,
                billedUsd = summary.BilledUsd,
                budgetUsd = summary.EffectiveMonthlyBudgetUsd,
                byPerson = summary.ByPerson,
                byProject = summary.ByProject,
                byPurpose = summary.ByPurpose,
                byProvider = summary.ByProvider,
            }));
    }

    private static object Map(AssistantSettingsView view) => new
    {
        enabled = view.Enabled,
        name = "DevWeave assistant",
        provider = view.Provider,
        model = view.Model,
        secondaryProvider = view.SecondaryProvider,
        secondaryModel = view.SecondaryModel,
        maxClassification = view.MaxClassification.ToString(),
        monthlyBudgetUsd = view.MonthlyBudgetUsd,
        effectiveMonthlyBudgetUsd = view.EffectiveMonthlyBudgetUsd,
        defaultMonthlyBudgetUsd = AssistantSettings.DefaultMonthlyBudgetUsd,
        dailyLimitPerPersonUsd = view.DailyLimitPerPersonUsd,
        atLimit = view.AtLimit.ToString(),
        requireSecondApprover = view.RequireSecondApprover,
        marginRate = view.MarginRate,
        billedThisMonthUsd = view.BilledThisMonthUsd,
        canManage = view.CanManage,
        updatedAt = view.UpdatedAt,
        assistantPrincipalId = view.AssistantPrincipalId?.Value,
    };

    private static async Task<IResult> ExecuteAsync<T>(Func<Task<T>> action, Func<T, IResult> success)
    {
        try { return success(await action()); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (UnauthorizedTenantException ex) { return Results.Json(new { error = ex.Message, kind = "forbidden" }, statusCode: StatusCodes.Status403Forbidden); }
        catch (AssistantDisabledException ex) { return Results.Conflict(new { error = ex.Message, kind = "disabled" }); }
        catch (AssistantLimitReachedException ex) { return Results.Json(new { error = ex.Message, kind = "limit" }, statusCode: StatusCodes.Status429TooManyRequests); }
        catch (AssistantPricingException ex) { return Results.Json(new { error = ex.Message, kind = "not-priced" }, statusCode: StatusCodes.Status503ServiceUnavailable); }
        catch (AssistantProviderException ex)
        {
            var status = ex.Failure switch
            {
                AssistantProviderFailure.RateLimited => StatusCodes.Status429TooManyRequests,
                AssistantProviderFailure.Rejected => StatusCodes.Status502BadGateway,
                _ => StatusCodes.Status503ServiceUnavailable,
            };
            return Results.Json(new { error = ex.Message, kind = $"provider-{ex.Failure.ToString().ToLowerInvariant()}" }, statusCode: status);
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
    }
}

public sealed record UpdateAssistantSettingsRequest(
    bool Enabled,
    string MaxClassification,
    decimal? MonthlyBudgetUsd,
    decimal? DailyLimitPerPersonUsd,
    string AtLimit,
    bool RequireSecondApprover);
