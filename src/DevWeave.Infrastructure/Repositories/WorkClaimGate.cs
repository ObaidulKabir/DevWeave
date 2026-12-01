using DevWeave.Application.Abstractions;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

/// <summary>
/// Serializes work claims per project with a PostgreSQL transaction-scoped advisory lock. A claim takes the
/// lock, reads the current ready set, and writes its claim in the same transaction, so a second claim on the
/// project waits and then sees the first one committed. The lock disappears with the transaction.
/// </summary>
internal sealed class WorkClaimGate(DevWeaveDbContext db) : IWorkClaimGate
{
    public async Task<T> RunAsync<T>(ProjectId projectId, Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await LockAsync(projectId, ct);
            return await action(ct);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(projectId, ct);
        var result = await action(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private Task<int> LockAsync(ProjectId projectId, CancellationToken ct)
    {
        // A project id is a GUID; its first eight bytes make a stable 64-bit lock key.
        var key = BitConverter.ToInt64(projectId.Value.ToByteArray(), 0);
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", ct);
    }
}
