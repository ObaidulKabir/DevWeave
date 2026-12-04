using DevWeave.Application.Abstractions;
using DevWeave.Domain.Assistant;
using DevWeave.Domain.Identity;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

internal sealed class AssistantRepository(DevWeaveDbContext db) : IAssistantRepository
{
    public Task<AssistantSettings?> GetSettingsAsync(TenantId tenant, CancellationToken ct = default) =>
        db.AssistantSettings.SingleOrDefaultAsync(s => s.TenantId == tenant, ct);

    public Task AddSettingsAsync(AssistantSettings settings, CancellationToken ct = default)
    {
        db.AssistantSettings.Add(settings);
        return Task.CompletedTask;
    }

    public Task AddUsageAsync(AssistantUsageRecord record, CancellationToken ct = default)
    {
        db.AssistantUsage.Add(record);
        return Task.CompletedTask;
    }

    public async Task<decimal> SumBilledAsync(TenantId tenant, DateTimeOffset from, DateTimeOffset to, PrincipalId? person,
        CancellationToken ct = default) =>
        await db.AssistantUsage.AsNoTracking()
            .Where(r => r.TenantId == tenant && r.StartedAt >= from && r.StartedAt < to && (person == null || r.RequestedBy == person))
            .SumAsync(r => (decimal?)r.BilledUsd, ct) ?? 0m;

    public async Task<IReadOnlyList<AssistantUsageRecord>> ListUsageAsync(TenantId tenant, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct = default) =>
        await db.AssistantUsage.AsNoTracking()
            .Where(r => r.TenantId == tenant && r.StartedAt >= from && r.StartedAt < to)
            .OrderBy(r => r.StartedAt)
            .ToListAsync(ct);
}
