using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevWeave.Application.SourceControl;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.Tests.SourceControl;

public sealed class GitHubTests
{
    private static WorkItem Work(string key) =>
        WorkItem.Create(TenantId.New(), ProjectId.New(), key, "Title", "Text", null, null, null, WorkPriority.Normal, PrincipalId.New());

    [Theory]
    [InlineData("feature/W-1-checkout", "W-1")]
    [InlineData("feature/w-12_checkout", "W-12")]
    [InlineData("W-1: order, and W-12", "W-1,W-12")]
    [InlineData("web-1-a", "WEB-1-A")]
    [InlineData("WEB-1-A after WEB-1", "WEB-1,WEB-1-A")]
    [InlineData("W-123", "")]
    [InlineData("NEW-1", "")]
    [InlineData("Sign in with login", "")]
    [InlineData("[login] Remember me", "login")]
    [InlineData("ক-৭ নতুন পাতা", "ক-৭")]
    [InlineData("W-1", "W-1")]
    public void Work_is_found_by_its_whole_key(string text, string expected)
    {
        var work = new[] { "W-1", "W-12", "WEB-1", "WEB-1-A", "login", "ক-৭" }.Select(Work).ToArray();
        var found = WorkReferences.Find(work, text).Select(id => work.Single(item => item.Id == id).Key).Order(StringComparer.Ordinal);
        Assert.Equal(expected, string.Join(',', found));
    }

    [Fact]
    public void Only_the_secret_makes_a_signature()
    {
        var body = Encoding.UTF8.GetBytes("{\"zen\":\"Keep it simple.\"}");
        string Sign(string secret, byte[] signed) => $"sha256={Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signed))}";

        Assert.True(GitHubMessages.IsSigned(body, "right", Sign("right", body)));
        Assert.False(GitHubMessages.IsSigned(body, "right", Sign("wrong", body)));
        Assert.False(GitHubMessages.IsSigned([.. body, 32], "right", Sign("right", body)));
        foreach (var broken in new[] { null, "", "sha256=", "sha256=zz", "sha1=abcd", Sign("right", body)[7..] })
            Assert.False(GitHubMessages.IsSigned(body, "right", broken));
    }

    [Fact]
    public void A_push_is_read_without_what_people_wrote_in_their_commits()
    {
        var now = DateTimeOffset.UtcNow;
        var (head, older) = (new string('a', 40), new string('b', 40));
        JsonElement Message(string reference, bool deleted = false, object? pushedAt = null) => JsonSerializer.SerializeToElement(new
        {
            @ref = reference, after = deleted ? new string('0', 40) : head, deleted, repository = new { full_name = "acme/shop", pushed_at = pushedAt ?? now.AddHours(-1).ToUnixTimeSeconds() },
            commits = new object[]
            {
                new { id = older, distinct = false, message = "Merge main", added = new[] { "a.cs" }, removed = Array.Empty<string>(), modified = Array.Empty<string>() },
                new { id = head, distinct = true, message = "password=hunter2", added = new[] { "b.cs" }, removed = new[] { "c.cs" }, modified = new[] { "d.cs" } },
                new { id = "not a commit" },
            },
        });

        var push = GitHubMessages.Push(Message("refs/heads/feature/w-1"), now)!;
        Assert.Equal(("feature/w-1", head, true), (push.Branch, push.HeadSha, push.Complete));
        Assert.InRange(push.At, now.AddMinutes(-61), now.AddMinutes(-59));
        Assert.Equal([(older, false, "a.cs"), (head, true, "b.cs,d.cs,c.cs")], push.Commits.Select(commit => (commit.Sha, commit.Distinct, string.Join(',', commit.Paths))));

        // A tag and a deleted branch are no push to a branch, and a time that has not come yet is not believed.
        Assert.Null(GitHubMessages.Push(Message("refs/tags/v1"), now));
        Assert.Null(GitHubMessages.Push(Message("refs/heads/feature/w-1", deleted: true), now));
        Assert.Null(GitHubMessages.Push(JsonSerializer.SerializeToElement(new { @ref = "refs/heads/x" }), now));
        foreach (var odd in new object[] { now.AddDays(1).ToUnixTimeSeconds(), long.MaxValue, -5, "2026-12-11" })
            Assert.Equal(now, GitHubMessages.Push(Message("refs/heads/x", pushedAt: odd), now)!.At);
    }

    [Fact]
    public void A_message_is_read_as_json_or_as_the_form_github_offers_first()
    {
        const string json = "{\"repository\":{\"full_name\":\"acme/shop\"},\"title\":\"50% & more + ক\"}";
        var form = Encoding.UTF8.GetBytes($"payload={System.Net.WebUtility.UrlEncode(json)}");

        Assert.Equal("acme/shop", GitHubMessages.RepositoryOf(GitHubMessages.Read(Encoding.UTF8.GetBytes(json), "application/json")!.Value));
        Assert.Equal("50% & more + ক", GitHubMessages.Read(form, "application/x-www-form-urlencoded; charset=utf-8")!.Value.GetProperty("title").GetString());
        Assert.Null(GitHubMessages.Read(form, "application/json"));
        Assert.Null(GitHubMessages.Read("[]"u8.ToArray(), "application/json"));
        Assert.Null(GitHubMessages.Read([], null));
    }

    [Theory]
    [InlineData("completed", "success", CheckResult.Passed)]
    [InlineData("completed", "failure", CheckResult.Failed)]
    [InlineData("completed", "cancelled", CheckResult.Failed)]
    [InlineData("completed", "timed_out", CheckResult.Failed)]
    [InlineData("completed", "skipped", CheckResult.Skipped)]
    [InlineData("in_progress", null, CheckResult.Running)]
    [InlineData("queued", null, CheckResult.Running)]
    public void A_test_has_one_of_four_results(string status, string? conclusion, CheckResult expected)
    {
        var message = JsonSerializer.SerializeToElement(new
        {
            check_run = new { id = 5, name = "build", status, conclusion, head_sha = new string('A', 40), html_url = "https://github.com/acme/shop/runs/5", check_suite = new { id = 3 } },
        });
        Assert.Equal(new CheckFacts(new string('a', 40), "3", "build", 5, expected, "https://github.com/acme/shop/runs/5"), GitHubMessages.CheckRun(message));
    }

    [Fact]
    public void A_link_that_is_not_a_web_address_is_left_out()
    {
        var message = JsonSerializer.SerializeToElement(new { id = 1, context = "ci", state = "error", sha = new string('a', 40), target_url = "javascript:alert(1)" });
        Assert.Equal(new CheckFacts(new string('a', 40), "status", "ci", 1, CheckResult.Failed, null), GitHubMessages.Status(message));
    }

    [Fact]
    public void Messages_that_are_not_what_they_should_be_are_not_guessed_at()
    {
        foreach (var json in new[] { "{}", "{\"pull_request\":[]}", "{\"pull_request\":{\"number\":\"1\"}}", "{\"pull_request\":{\"number\":1,\"title\":\"x\",\"head\":{\"ref\":\"b\",\"sha\":\"short\"},\"updated_at\":\"2026-12-07T10:00:00Z\"}}" })
        {
            var message = JsonSerializer.Deserialize<JsonElement>(json);
            Assert.Null(GitHubMessages.PullRequest(message));
            Assert.Null(GitHubMessages.CheckRun(message));
            Assert.Null(GitHubMessages.Status(message));
        }
    }

    [Fact]
    public void An_agent_is_told_where_to_go_on()
    {
        var work = Work("W-1");
        PullRequestView View(PullRequestState state, TestState tests) => new("acme/shop", 7, "Order", "w-1", state, tests, [], DateTimeOffset.UtcNow);

        Assert.Contains("already open on branch w-1", Assert.Single(PullRequestAdvice.Warnings(work, [View(PullRequestState.Open, TestState.Passed)])));
        Assert.Contains("already merged", Assert.Single(PullRequestAdvice.Warnings(work, [View(PullRequestState.Merged, TestState.Passed)])));
        Assert.Contains("closed without being merged", Assert.Single(PullRequestAdvice.Warnings(work, [View(PullRequestState.Closed, TestState.None)])));
        Assert.Empty(PullRequestAdvice.Warnings(work, []));

        work.Report(ReportedExecutionState.Completed, PrincipalId.New(), "done", work.Version);
        Assert.Empty(PullRequestAdvice.Warnings(work, [View(PullRequestState.Merged, TestState.Passed)]));
        Assert.Empty(PullRequestAdvice.Warnings(work, [View(PullRequestState.Open, TestState.Passed)]));
        Assert.Contains("failed", Assert.Single(PullRequestAdvice.Warnings(work, [View(PullRequestState.Open, TestState.Failed)])));
    }

    [Fact]
    public void An_agent_is_told_to_name_the_work_where_DevWeave_looks()
    {
        Assert.StartsWith("Put W-1 in the branch name or in the title", PullRequestAdvice.Rule(Work("W-1"), readsTitles: true));
        var branchOnly = PullRequestAdvice.Rule(Work("W-1"), readsTitles: false);
        Assert.StartsWith("Put W-1 in the branch name of your pull request", branchOnly);
        Assert.DoesNotContain("in the title", branchOnly);

        // Git allows no brackets in a branch name, so only a title can name a key that is only letters.
        Assert.StartsWith("Put [login] in the title", PullRequestAdvice.Rule(Work("login"), readsTitles: true));
        Assert.Contains("does not let DevWeave read titles", PullRequestAdvice.Rule(Work("login"), readsTitles: false));
    }
}
