using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.SourceControl;

public enum PullRequestState
{
    Open = 1,
    /// <summary>Open, but its author says it is not ready to look at.</summary>
    Draft = 2,
    Merged = 3,
    /// <summary>Closed without merging.</summary>
    Closed = 4,
}

/// <summary>What GitHub says about a pull request in one message.</summary>
public sealed record PullRequestFacts(int Number, string Title, string Branch, string HeadSha, PullRequestState State, DateTimeOffset UpdatedAt);

/// <summary>A pull request as GitHub last described it, and the work it names.</summary>
public sealed class PullRequest
{
    public const int MaxTitle = 300;

    public Guid Id { get; private set; }
    public TenantId TenantId { get; private set; } = default!;
    public ProjectId ProjectId { get; private set; } = default!;
    public RepositoryConnectionId ConnectionId { get; private set; } = default!;
    public int Number { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Branch { get; private set; } = string.Empty;
    /// <summary>The newest commit on the branch. Its tests are the ones that count.</summary>
    public string HeadSha { get; private set; } = string.Empty;
    public PullRequestState State { get; private set; }
    public IReadOnlyList<Guid> WorkItemIds { get; private set; } = [];
    /// <summary>When it last changed, by GitHub's clock.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    private PullRequest() { }

    public static PullRequest See(RepositoryConnection connection, PullRequestFacts facts, IEnumerable<WorkItemId> work)
    {
        var pullRequest = new PullRequest
        {
            Id = Guid.NewGuid(), TenantId = connection.TenantId, ProjectId = connection.ProjectId, ConnectionId = connection.Id, Number = facts.Number,
        };
        pullRequest.Take(facts, work);
        return pullRequest;
    }

    /// <summary>Messages can arrive late or twice, so one that describes an earlier moment changes nothing.</summary>
    public bool Update(PullRequestFacts facts, IEnumerable<WorkItemId> work)
    {
        if (facts.Number != Number)
            throw new ArgumentException("These facts are about another pull request.", nameof(facts));
        if (facts.UpdatedAt < UpdatedAt)
            return false;
        Take(facts, work);
        return true;
    }

    private void Take(PullRequestFacts facts, IEnumerable<WorkItemId> work)
    {
        Title = facts.Title.Length <= MaxTitle ? facts.Title : facts.Title[..MaxTitle];
        Branch = facts.Branch;
        HeadSha = facts.HeadSha;
        State = facts.State;
        UpdatedAt = facts.UpdatedAt;
        WorkItemIds = work.Select(id => id.Value).Distinct().ToArray();
    }
}
