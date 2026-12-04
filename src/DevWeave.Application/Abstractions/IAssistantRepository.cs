using DevWeave.Domain.Assistant;
using DevWeave.Domain.Identity;

namespace DevWeave.Application.Abstractions;

public interface IAssistantRepository
{
    Task<AssistantSettings?> GetSettingsAsync(TenantId tenant, CancellationToken ct = default);
    Task AddSettingsAsync(AssistantSettings settings, CancellationToken ct = default);

    Task AddUsageAsync(AssistantUsageRecord record, CancellationToken ct = default);

    /// <summary>What the tenant has been billed in [from, to), optionally for one person only.</summary>
    Task<decimal> SumBilledAsync(TenantId tenant, DateTimeOffset from, DateTimeOffset to, PrincipalId? person,
        CancellationToken ct = default);

    Task<IReadOnlyList<AssistantUsageRecord>> ListUsageAsync(TenantId tenant, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct = default);
}
