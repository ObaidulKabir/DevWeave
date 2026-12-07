using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.SourceControl;

public enum CheckResult
{
    Running = 1,
    Passed = 2,
    Failed = 3,
    /// <summary>It did not have to run.</summary>
    Skipped = 4,
}

/// <summary>
/// What GitHub says about one automatic test of one commit. A test can run more than once: <see cref="Run"/> grows with every run.
/// <see cref="Suite"/> tells apart tests with the same name that belong to different workflows.
/// </summary>
public sealed record CheckFacts(string Sha, string Suite, string Name, long Run, CheckResult Result, string? Url);

/// <summary>One automatic test of one commit, with the result of its newest run.</summary>
public sealed class CommitCheck
{
    public const int MaxName = 200;
    public const int MaxUrl = 1000;

    public Guid Id { get; private set; }
    public TenantId TenantId { get; private set; } = default!;
    public ProjectId ProjectId { get; private set; } = default!;
    public RepositoryConnectionId ConnectionId { get; private set; } = default!;
    public string Sha { get; private set; } = string.Empty;
    public string Suite { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public long Run { get; private set; }
    public CheckResult Result { get; private set; }
    public string? Url { get; private set; }
    public DateTimeOffset HeardAt { get; private set; }

    private CommitCheck() { }

    public static string ShortName(string name) => name.Length <= MaxName ? name : name[..MaxName];

    public static CommitCheck See(RepositoryConnection connection, CheckFacts facts, DateTimeOffset now)
    {
        var check = new CommitCheck
        {
            Id = Guid.NewGuid(), TenantId = connection.TenantId, ProjectId = connection.ProjectId, ConnectionId = connection.Id,
            Sha = facts.Sha, Suite = facts.Suite, Name = ShortName(facts.Name),
        };
        check.Take(facts, now);
        return check;
    }

    /// <summary>An earlier run changes nothing, and neither does "it started" once the same run has a result.</summary>
    public bool Update(CheckFacts facts, DateTimeOffset now)
    {
        if (facts.Run < Run || (facts.Run == Run && facts.Result == CheckResult.Running))
            return false;
        Take(facts, now);
        return true;
    }

    private void Take(CheckFacts facts, DateTimeOffset now)
    {
        Run = facts.Run;
        Result = facts.Result;
        Url = facts.Url?.Length <= MaxUrl ? facts.Url : null;
        HeardAt = now;
    }
}
