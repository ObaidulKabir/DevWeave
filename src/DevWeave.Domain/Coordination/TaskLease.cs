using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Coordination;

public enum LeaseStatus
{
    Active,
    Released,
    Expired,
    Revoked
}

public sealed class TaskLease
{
    /// <summary>
    /// The longest an agent holds a part of the code without asking again (rule 7 of docs/control-plane-rules.md). Claimed work
    /// items have the same limit. Who is still working renews it as often as needed.
    /// </summary>
    public static readonly TimeSpan MaxHold = TimeSpan.FromHours(8);

    public LeaseId Id { get; }
    public TenantId TenantId { get; }
    public ProjectId ProjectId { get; }
    public WorkPackageId WorkPackageId { get; }
    public RuntimeId RuntimeId { get; }
    public string ResourceScope { get; }
    public long Fence { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public LeaseStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    /// <summary>The branch its holder pushes to. Null for leases from before leases had one.</summary>
    public string? Branch { get; private set; }
    /// <summary>When it was released, revoked or found to have run out. Null while it is active.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>When it ended or will end. Null for a lease that ended before DevWeave kept the time.</summary>
    public DateTimeOffset? EndsAt => EndedAt ?? (Status == LeaseStatus.Active ? ExpiresAt : null);

    private TaskLease(
        LeaseId id,
        TenantId tenantId,
        ProjectId projectId,
        WorkPackageId workPackageId,
        RuntimeId runtimeId,
        string resourceScope,
        long fence,
        DateTimeOffset expiresAt,
        LeaseStatus status,
        DateTimeOffset createdAt)
    {
        Id = id;
        TenantId = tenantId;
        ProjectId = projectId;
        WorkPackageId = workPackageId;
        RuntimeId = runtimeId;
        ResourceScope = resourceScope;
        Fence = fence;
        ExpiresAt = expiresAt;
        Status = status;
        CreatedAt = createdAt;
    }

    public static TaskLease Acquire(
        TenantId tenantId,
        ProjectId projectId,
        WorkPackageId workPackageId,
        RuntimeId runtimeId,
        string resourceScope,
        long fence,
        TimeSpan duration)
    {
        return new TaskLease(
            LeaseId.New(),
            tenantId,
            projectId,
            workPackageId,
            runtimeId,
            resourceScope,
            fence,
            DateTimeOffset.UtcNow.Add(duration < MaxHold ? duration : MaxHold),
            LeaseStatus.Active,
            DateTimeOffset.UtcNow);
    }

    public void WorksOn(string branch) => Branch = branch;

    public void Renew(long expectedFence, DateTimeOffset newExpiry)
    {
        if (Fence != expectedFence)
            throw new InvalidOperationException("Fencing token mismatch.");

        if (Status != LeaseStatus.Active)
            throw new InvalidOperationException("Lease is not active.");

        // Somebody else may have taken this part since it ran out.
        var now = DateTimeOffset.UtcNow;
        if (ExpiresAt <= now)
            throw new InvalidOperationException("This lease ran out, so it cannot be renewed. Take the work again with request_assignment.");

        ExpiresAt = newExpiry < now + MaxHold ? newExpiry : now + MaxHold;
    }

    public void Release(long expectedFence)
    {
        if (Fence != expectedFence)
            throw new InvalidOperationException("Fencing token mismatch.");

        Status = LeaseStatus.Released;
        End();
    }

    /// <summary>
    /// Drops an active lease whose expiry has passed so the scope can be taken again.
    /// The partial unique index only ignores non-active rows.
    /// </summary>
    public void Expire()
    {
        if (Status != LeaseStatus.Active)
            throw new InvalidOperationException("Lease is not active.");

        Status = LeaseStatus.Expired;
        End();
    }

    /// <summary>
    /// Ends an active lease because the work moved onto a continuation package.
    /// The holder takes a new lease there; this one cannot be renewed.
    /// </summary>
    public void Revoke()
    {
        if (Status != LeaseStatus.Active)
            throw new InvalidOperationException("Lease is not active.");

        Status = LeaseStatus.Revoked;
        End();
    }

    /// <summary>One that ran out some time ago ended then, not when somebody noticed.</summary>
    private void End()
    {
        var now = DateTimeOffset.UtcNow;
        EndedAt = ExpiresAt < now ? ExpiresAt : now;
    }
}
