using DevWeave.Application.Abstractions;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

internal sealed class SourceControlRepository(DevWeaveDbContext db) : ISourceControlRepository
{
    public async Task<IReadOnlyList<RepositoryConnection>> ListConnectionsAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
        await db.RepositoryConnections
            .Where(connection => connection.TenantId == tenantId && connection.ProjectId == projectId)
            .OrderBy(connection => connection.Repository)
            .ToListAsync(ct);

    public Task<RepositoryConnection?> GetConnectionAsync(TenantId tenantId, ProjectId projectId, RepositoryConnectionId id, CancellationToken ct = default) =>
        db.RepositoryConnections.SingleOrDefaultAsync(connection =>
            connection.TenantId == tenantId && connection.ProjectId == projectId && connection.Id == id, ct);

    public void Add(RepositoryConnection connection) => db.RepositoryConnections.Add(connection);

    public Task LockAsync(RepositoryConnectionId id, CancellationToken ct = default)
    {
        // An id is a GUID; its first eight bytes make a stable 64-bit lock key.
        var key = BitConverter.ToInt64(id.Value.ToByteArray(), 0);
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", ct);
    }

    public Task<PullRequest?> GetPullRequestAsync(RepositoryConnection connection, int number, CancellationToken ct = default) =>
        db.PullRequests.SingleOrDefaultAsync(pullRequest =>
            pullRequest.TenantId == connection.TenantId && pullRequest.ConnectionId == connection.Id && pullRequest.Number == number, ct);

    public void Add(PullRequest pullRequest) => db.PullRequests.Add(pullRequest);

    public Task ForgetTitlesAsync(RepositoryConnection connection, CancellationToken ct = default) =>
        db.PullRequests
            .Where(pullRequest => pullRequest.TenantId == connection.TenantId && pullRequest.ConnectionId == connection.Id && pullRequest.Title != "")
            .ExecuteUpdateAsync(set => set.SetProperty(pullRequest => pullRequest.Title, ""), ct);

    public async Task<IReadOnlyList<PullRequest>> ListWithWorkAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
        await db.PullRequests.AsNoTracking()
            .Where(pullRequest => pullRequest.TenantId == tenantId && pullRequest.ProjectId == projectId && pullRequest.WorkItemIds.Count > 0)
            .OrderByDescending(pullRequest => pullRequest.UpdatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<PullRequest>> ListPullRequestsAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default) =>
        await db.PullRequests.AsNoTracking()
            .Where(pullRequest => pullRequest.TenantId == tenantId && pullRequest.ProjectId == projectId)
            .OrderByDescending(pullRequest => pullRequest.UpdatedAt)
            .Take(limit)
            .ToListAsync(ct);

    public Task<CommitCheck?> GetCheckAsync(RepositoryConnection connection, string sha, string suite, string name, CancellationToken ct = default) =>
        db.CommitChecks.SingleOrDefaultAsync(check =>
            check.TenantId == connection.TenantId && check.ConnectionId == connection.Id && check.Sha == sha && check.Suite == suite && check.Name == name, ct);

    public void Add(CommitCheck check) => db.CommitChecks.Add(check);

    public async Task<IReadOnlyList<CommitCheck>> ListChecksAsync(TenantId tenantId, ProjectId projectId, IReadOnlyCollection<string> shas, CancellationToken ct = default) =>
        shas.Count == 0 ? [] : await db.CommitChecks.AsNoTracking()
            .Where(check => check.TenantId == tenantId && check.ProjectId == projectId && shas.Contains(check.Sha) && check.Result != CheckResult.Skipped)
            .ToListAsync(ct);

    public Task ForgetChecksAsync(RepositoryConnection connection, DateTimeOffset heardBefore, CancellationToken ct = default) =>
        db.CommitChecks
            .Where(check => check.TenantId == connection.TenantId && check.ConnectionId == connection.Id && check.HeardAt < heardBefore &&
                            !db.PullRequests.Any(pullRequest => pullRequest.ConnectionId == check.ConnectionId && pullRequest.HeadSha == check.Sha))
            .ExecuteDeleteAsync(ct);

    public void Add(SourceControlFinding finding) => db.SourceControlFindings.Add(finding);

    public Task<bool> HasFindingAsync(RepositoryConnection connection, AgentControl control, string branch, string commitSha, CancellationToken ct = default) =>
        db.SourceControlFindings.AnyAsync(finding => finding.TenantId == connection.TenantId && finding.ConnectionId == connection.Id &&
            finding.Control == control && finding.Branch == branch && finding.CommitSha == commitSha, ct);

    public async Task<IReadOnlyList<SourceControlFinding>> ListFindingsAsync(TenantId tenantId, ProjectId projectId, WorkPackageId? workPackageId, int limit, CancellationToken ct = default)
    {
        var findings = db.SourceControlFindings.AsNoTracking().Where(finding => finding.TenantId == tenantId && finding.ProjectId == projectId);
        if (workPackageId is not null)
            findings = findings.Where(finding => finding.WorkPackageId == workPackageId);
        return await findings.OrderByDescending(finding => finding.SeenAt).Take(limit).ToListAsync(ct);
    }

    public async Task ForgetChangedPathsAsync(RepositoryConnection connection, CancellationToken ct = default)
    {
        var name = connection.Repository.ToLowerInvariant();
        var none = Array.Empty<string>();
        await db.ChangeSets
            .Where(changeSet => changeSet.TenantId == connection.TenantId && changeSet.ProjectId == connection.ProjectId && changeSet.Origin == ChangeSetOrigin.GitHub &&
                                db.CodebaseTargets.Any(target => target.Id == changeSet.CodebaseTargetId && target.RepositoryId.ToLower() == name))
            .ExecuteUpdateAsync(set => set.SetProperty(changeSet => changeSet.ChangedPathMetadata, none), ct);
        // What it says about files outside a scope names some of them.
        await db.SourceControlFindings
            .Where(finding => finding.TenantId == connection.TenantId && finding.ConnectionId == connection.Id &&
                              finding.Control == AgentControl.LeaseScope && finding.Outcome != FindingOutcome.Unknown)
            .ExecuteUpdateAsync(set => set.SetProperty(finding => finding.Says, "Changed files outside the scope of the lease. Their names are no longer kept."), ct);
    }
}
