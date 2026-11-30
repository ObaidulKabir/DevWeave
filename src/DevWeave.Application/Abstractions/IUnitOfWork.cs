namespace DevWeave.Application.Abstractions;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>
/// Lets a use case recover from a lost optimistic-concurrency race: drop the writes that just failed so
/// the same request can read the current state and try again.
/// </summary>
public interface IConflictRecovery
{
    void DiscardPendingChanges();
}

/// <summary>
/// Runs an action while holding an exclusive per-project claim lock for the length of one database
/// transaction. Claims on the same project queue up behind each other instead of racing, so each sees the
/// previous claim already committed. The lock is released when the transaction ends; an exception rolls the
/// transaction back.
/// </summary>
public interface IWorkClaimGate
{
    Task<T> RunAsync<T>(DevWeave.Domain.Projects.ProjectId projectId, Func<CancellationToken, Task<T>> action, CancellationToken ct = default);
}

/// <summary>
/// Runs several unit-of-work saves as one database transaction. A failure rolls every save back.
/// </summary>
public interface ITransactionRunner
{
    Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken ct = default);
}