using DevWeave.Application.Abstractions;
using DevWeave.Domain.Coordination;

namespace DevWeave.Application.Coordination;

/// <summary>
/// Moves still-active leases onto a continuation package so the same runtime can take the work
/// again. The old lease is revoked and cannot be renewed.
/// </summary>
internal static class LeaseHandoff
{
    public static async Task MoveActiveAsync(
        ICoordinationRepository coordination,
        WorkPackage from,
        WorkPackage to,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var lease in await coordination.ListLeasesByWorkPackageAsync(from.TenantId, from.Id, ct))
        {
            if (lease.Status != LeaseStatus.Active || lease.ExpiresAt <= now)
                continue;

            var moved = TaskLease.Acquire(
                from.TenantId,
                from.ProjectId,
                to.Id,
                lease.RuntimeId,
                lease.ResourceScope,
                now.Ticks,
                lease.ExpiresAt - now);
            // The agent goes on with what it already pushed.
            if (lease.Branch is { } branch)
                moved.WorksOn(branch);
            lease.Revoke();
            await coordination.AddLeaseAsync(moved, ct);
        }
    }
}
