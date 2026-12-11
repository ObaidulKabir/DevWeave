using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>What GitHub's news means for an agent: what to write so people see it, where to go on, and what is still wrong.</summary>
public static class PullRequestAdvice
{
    private const int MaxNames = 10;

    /// <summary>A pull request as agents read it. Its title is left out: they need what happened to it, not what it calls itself.</summary>
    public static object ForAgent(PullRequestView view) => new
    {
        repository = view.Repository,
        number = view.Number,
        url = view.Url,
        branch = view.Branch,
        state = view.State.ToString(),
        tests = view.Tests.ToString(),
        failedTests = view.Failed.Count == 0 ? null : view.Failed.Select(check => check.Name).Distinct().Take(MaxNames).ToArray(),
    };

    /// <summary>Where to write the work's key. Titles only count where the project lets DevWeave read them.</summary>
    public static string Rule(WorkItem work, bool readsTitles)
    {
        const string then = "People then see its tests, and whether it is merged, next to this work.";
        var mark = WorkReferences.Mark(work.Key);
        // Git does not allow brackets in a branch name, so a key that is only letters can only be named in a title.
        if (mark != work.Key)
            return readsTitles
                ? $"Put {mark} in the title of your pull request. A branch name cannot hold the brackets. {then}"
                : $"This work's key is only letters, so only the title of a pull request can name it, as {mark}, and this project does not let DevWeave read titles. " +
                  "People do not see the tests of your pull request next to this work.";
        return readsTitles
            ? $"Put {mark} in the branch name or in the title of your pull request. {then}"
            : $"Put {mark} in the branch name of your pull request, for example feature/{mark}-checkout. This project does not let DevWeave read titles. {then}";
    }

    /// <summary>Where the project watches or enforces the branches of leases, the two rules would otherwise say different things.</summary>
    public const string LeaseBranchComesFirst =
        "If you hold a lease on the work package this belongs to, push to the branch of your lease instead: its name already contains the work.";

    /// <summary>For whoever has the work now.</summary>
    public static IReadOnlyList<string> Warnings(WorkItem work, IReadOnlyList<PullRequestView> pullRequests)
    {
        var finished = work.ReportedState == ReportedExecutionState.Completed;
        var open = pullRequests.Where(view => view.IsOpen).ToArray();
        if (open.Length > 0)
            return open.Where(view => view.Tests == TestState.Failed || !finished).Select(view => view.Tests == TestState.Failed
                ? $"{Name(view)} for this work is open, and these tests failed on GitHub: {FailedNames(view)}. Put that right on its branch, {view.Branch}. Do not open another one."
                : $"{Name(view)} for this work is already open on branch {view.Branch}. Go on there. Do not open another one.").ToArray();
        if (finished || pullRequests.Count == 0)
            return [];
        var last = pullRequests[0];
        return [last.State == PullRequestState.Merged
            ? $"{Name(last)} for this work is already merged. Start a new branch from the newest code for what is still wrong or missing."
            : $"{Name(last)} for this work was closed without being merged. Find out why before you use its branch, {last.Branch}."];
    }

    /// <summary>For an agent that just said the work is finished: what the person who checks it is going to see.</summary>
    public static string? AfterFinishing(WorkItem work, ProjectPullRequests project)
    {
        var pullRequests = project.For(work.Id);
        if (pullRequests.Count == 0)
            return !project.Connected ? null
                : project.ReadsTitles
                    ? $"DevWeave knows no pull request that names {WorkReferences.Mark(work.Key)} in its branch name or title, so the person who checks this sees no tests. " +
                      "If you just opened one that does, GitHub may need a minute. Otherwise put it in the title."
                    : $"DevWeave knows no pull request that names {WorkReferences.Mark(work.Key)} in its branch name, so the person who checks this sees no tests. " +
                      $"If you just opened one that does, GitHub may need a minute. {Rule(work, readsTitles: false)}";
        if (pullRequests.FirstOrDefault(view => view is { IsOpen: true, Tests: TestState.Failed }) is { } failed)
            return $"These tests of {Name(failed)} failed on GitHub: {FailedNames(failed)}. The person who checks this sees that too. " +
                   "Report the work InProgress again, put it right, and report Completed when they pass.";
        return pullRequests.FirstOrDefault(view => view is { IsOpen: true, Tests: TestState.Running }) is { } running
            ? $"The tests of {Name(running)} are still running on GitHub. Look at list_work_items again before you take other work."
            : null;
    }

    private static string Name(PullRequestView view) => $"Pull request #{view.Number} in {view.Repository}";

    private static string FailedNames(PullRequestView view)
    {
        var names = view.Failed.Select(check => check.Name).Distinct().ToArray();
        return string.Join(", ", names.Take(MaxNames)) + (names.Length > MaxNames ? $" and {names.Length - MaxNames} more" : "");
    }
}
