namespace DevWeave.Application.Platform;

/// <summary>What the platform sees of a tenant (ADR-006): its name and numbers. Nothing a tenant wrote.</summary>
public sealed record TenantFigures(Guid Id, string Name, DateTimeOffset RegisteredAt, int Members, int Projects, DateTimeOffset? LastActivityAt);

/// <summary>Whether a project is working for its owner, in numbers and times. Only its name is the tenant's own word.</summary>
public sealed record ProjectFigures(
    Guid TenantId,
    Guid ProjectId,
    string Name,
    bool PlanLocked,
    int OpenWork,
    int StuckWork,
    int WorkToCheck,
    int DesignToApprove,
    DateTimeOffset? OldestWaitingSince,
    DateTimeOffset? AgentLastHeardAt,
    int FinishedLast30Days);

public sealed record PlatformFigures(IReadOnlyList<TenantFigures> Tenants, IReadOnlyList<ProjectFigures> Projects);

/// <summary>Reads across tenants, and only what the database lets the platform's role see.</summary>
public interface IPlatformFigures
{
    Task<PlatformFigures> ReadAsync(CancellationToken ct = default);
}
