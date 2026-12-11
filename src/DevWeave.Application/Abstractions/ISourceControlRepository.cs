using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.Abstractions;

public interface ISourceControlRepository
{
    Task<IReadOnlyList<RepositoryConnection>> ListConnectionsAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);
    Task<RepositoryConnection?> GetConnectionAsync(TenantId tenantId, ProjectId projectId, RepositoryConnectionId id, CancellationToken ct = default);
    void Add(RepositoryConnection connection);

    /// <summary>Makes messages about one repository wait for each other until the transaction ends.</summary>
    Task LockAsync(RepositoryConnectionId id, CancellationToken ct = default);

    Task<PullRequest?> GetPullRequestAsync(RepositoryConnection connection, int number, CancellationToken ct = default);
    void Add(PullRequest pullRequest);
    /// <summary>Empties the titles of the repository's pull requests, at once, when DevWeave may no longer keep them.</summary>
    Task ForgetTitlesAsync(RepositoryConnection connection, CancellationToken ct = default);
    /// <summary>The pull requests that name work, newest first.</summary>
    Task<IReadOnlyList<PullRequest>> ListWithWorkAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default);

    /// <summary>All pull requests, also those that name no work, the one that changed last first.</summary>
    Task<IReadOnlyList<PullRequest>> ListPullRequestsAsync(TenantId tenantId, ProjectId projectId, int limit, CancellationToken ct = default);

    Task<CommitCheck?> GetCheckAsync(RepositoryConnection connection, string sha, string suite, string name, CancellationToken ct = default);
    void Add(CommitCheck check);
    /// <summary>The tests of these commits, without those that did not have to run.</summary>
    Task<IReadOnlyList<CommitCheck>> ListChecksAsync(TenantId tenantId, ProjectId projectId, IReadOnlyCollection<string> shas, CancellationToken ct = default);
    /// <summary>Forgets tests of commits that are not the newest of any pull request. Every push to every branch brings some.</summary>
    Task ForgetChecksAsync(RepositoryConnection connection, DateTimeOffset heardBefore, CancellationToken ct = default);

    void Add(SourceControlFinding finding);
    /// <summary>Whether this was already noted about the same push.</summary>
    Task<bool> HasFindingAsync(RepositoryConnection connection, AgentControl control, string branch, string commitSha, CancellationToken ct = default);
    /// <summary>The newest first, of the project or of one work package.</summary>
    Task<IReadOnlyList<SourceControlFinding>> ListFindingsAsync(TenantId tenantId, ProjectId projectId, WorkPackageId? workPackageId, int limit, CancellationToken ct = default);
    /// <summary>Takes the names of changed files out of everything GitHub told, at once, when DevWeave may no longer keep them.</summary>
    Task ForgetChangedPathsAsync(RepositoryConnection connection, CancellationToken ct = default);
}
