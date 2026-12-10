using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Domain.Tests.SourceControl;

public sealed class SourceControlTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Sha = new('a', 40);
    private readonly RepositoryConnection _connection = RepositoryConnection.Connect(TenantId.New(), ProjectId.New(), "acme/shop", "sealed", PrincipalId.New());

    [Fact]
    public void A_message_about_an_earlier_moment_does_not_undo_a_later_one()
    {
        var work = WorkItemId.New();
        var pullRequest = PullRequest.See(_connection, new PullRequestFacts(7, "Order", "w-1", Sha, PullRequestState.Merged, Noon), [work, work]);
        Assert.Equal([work.Value], pullRequest.WorkItemIds);

        Assert.False(pullRequest.Update(new PullRequestFacts(7, "Old", "w-1", Sha, PullRequestState.Open, Noon.AddSeconds(-1)), []));
        Assert.Equal(PullRequestState.Merged, pullRequest.State);

        // GitHub's clock counts in seconds, so two changes can have the same time. The one that arrives last counts.
        Assert.True(pullRequest.Update(new PullRequestFacts(7, new string('x', 400), "w-1", Sha, PullRequestState.Open, Noon), []));
        Assert.Equal(PullRequest.MaxTitle, pullRequest.Title.Length);
        Assert.Empty(pullRequest.WorkItemIds);
    }

    [Fact]
    public void A_test_keeps_the_result_of_its_newest_run()
    {
        CheckFacts Facts(long run, CheckResult result) => new(Sha, "1", "build", run, result, null);
        var check = CommitCheck.See(_connection, Facts(10, CheckResult.Failed), Noon);

        Assert.False(check.Update(Facts(10, CheckResult.Running), Noon)); // "It started" arrived after "it failed".
        Assert.False(check.Update(Facts(9, CheckResult.Passed), Noon));
        Assert.Equal(CheckResult.Failed, check.Result);

        Assert.True(check.Update(Facts(11, CheckResult.Running), Noon)); // Somebody ran it again.
        Assert.True(check.Update(Facts(11, CheckResult.Passed), Noon));
        Assert.Equal(CheckResult.Passed, check.Result);
    }

    [Fact]
    public void A_disconnected_repository_can_come_back_with_a_new_secret()
    {
        _connection.Heard(Noon);
        _connection.Disconnect();
        Assert.False(_connection.IsConnected);

        _connection.UseSecret("another", PrincipalId.New());
        Assert.True(_connection.IsConnected);
        Assert.Null(_connection.LastHeardAt); // Nobody knows yet whether GitHub has the new one.
    }

    [Fact]
    public void A_connection_says_how_the_integration_registry_lists_it()
    {
        Assert.False(_connection.PullRequestTitles);
        Assert.Equal($"project:{_connection.ProjectId.Value}/repo:acme/shop", _connection.IntegrationScope);
        Assert.Equal($"repository-connection:{_connection.Id.Value}", _connection.CredentialReference);
        Assert.DoesNotContain("pull_request.title", _connection.AllowedMetadataFields);
        Assert.Contains("pull_request.head.sha", _connection.AllowedMetadataFields);

        _connection.AllowData(pullRequestTitles: true, changedPaths: false);
        Assert.Contains("pull_request.title", _connection.AllowedMetadataFields);
        Assert.DoesNotContain("push.commits.added", _connection.AllowedMetadataFields);
        _connection.AllowData(pullRequestTitles: false, changedPaths: true);
        Assert.DoesNotContain("pull_request.title", _connection.AllowedMetadataFields);
        Assert.Contains("push.commits.added", _connection.AllowedMetadataFields);

        var integration = Integration.Connect(_connection.TenantId, RepositoryConnection.Provider, _connection.IntegrationScope,
            _connection.CredentialReference, RepositoryConnection.MetadataFields(false));
        integration.AllowMetadata(_connection.AllowedMetadataFields);
        Assert.Equal(_connection.AllowedMetadataFields, integration.AllowedMetadataFields);
        integration.Disconnect();
        integration.Reconnect(_connection.CredentialReference);
        Assert.Equal(IntegrationStatus.Connected, integration.Status);
    }
}
