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

    Task<CommitCheck?> GetCheckAsync(RepositoryConnection connection, string sha, string suite, string name, CancellationToken ct = default);
    void Add(CommitCheck check);
    /// <summary>The tests of these commits, without those that did not have to run.</summary>
    Task<IReadOnlyList<CommitCheck>> ListChecksAsync(TenantId tenantId, ProjectId projectId, IReadOnlyCollection<string> shas, CancellationToken ct = default);
    /// <summary>Forgets tests of commits that are not the newest of any pull request. Every push to every branch brings some.</summary>
    Task ForgetChecksAsync(RepositoryConnection connection, DateTimeOffset heardBefore, CancellationToken ct = default);
}
