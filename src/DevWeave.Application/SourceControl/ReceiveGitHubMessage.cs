using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

public enum GitHubAnswer
{
    Taken = 1,
    /// <summary>Signed and understood, but nothing DevWeave keeps.</summary>
    NotNeeded = 2,
    NotConnected = 3,
    NotSigned = 4,
    OtherRepository = 5,
    Unreadable = 6,
}

/// <summary>The answer to one message. GitHub shows <see cref="Says"/> to whoever looks why something does not work.</summary>
public sealed record GitHubReply(GitHubAnswer Answer, string Says);

/// <summary>
/// Takes a message from GitHub about a pull request or a test. The signature is its only permission, so it is checked before
/// anything in the message is read. The same message may come twice, and an old one after a new one; neither does harm.
/// A message never changes the work itself: people read what GitHub says and decide.
/// </summary>
public sealed class ReceiveGitHubMessage(
    ISourceControlRepository sourceControl,
    IWorkPlanningRepository work,
    ISecretProtector protector,
    ITransactionRunner transactions,
    IUnitOfWork unitOfWork)
{
    /// <summary>How long the tests of a commit are kept that is not the newest of any pull request: one may still be opened for it.</summary>
    private static readonly TimeSpan KeepChecks = TimeSpan.FromDays(30);

    public async Task<GitHubReply> ExecuteAsync(TenantId tenantId, ProjectId projectId, RepositoryConnectionId connectionId, string? kind,
        string? signature, string? contentType, byte[] body, CancellationToken ct = default)
    {
        var connection = await sourceControl.GetConnectionAsync(tenantId, projectId, connectionId, ct);
        if (connection?.ProtectedSecret is null)
            return new(GitHubAnswer.NotConnected, "DevWeave does not listen to this repository any more. Connect it again in the project's settings, or delete this webhook.");
        if (protector.Unprotect(connection.ProtectedSecret) is not { } secret || !GitHubMessages.IsSigned(body, secret, signature))
            return new(GitHubAnswer.NotSigned, "The secret is missing or is not the one DevWeave expects. Make a new one in the project's settings and paste it here.");
        if (GitHubMessages.Read(body, contentType) is not { } message)
            return new(GitHubAnswer.Unreadable, "This is not a message DevWeave can read.");
        if (!string.Equals(GitHubMessages.RepositoryOf(message), connection.Repository, StringComparison.OrdinalIgnoreCase))
            return new(GitHubAnswer.OtherRepository, $"DevWeave expects messages about {connection.Repository} at this address.");

        var now = DateTimeOffset.UtcNow;
        var reply = new GitHubReply(GitHubAnswer.NotNeeded, "DevWeave does not need this kind of message.");
        await transactions.ExecuteAsync(async token =>
        {
            await sourceControl.LockAsync(connection.Id, token);
            reply = kind switch
            {
                "ping" => new(GitHubAnswer.Taken, "Connected. Pull requests that name work now show up in DevWeave."),
                "pull_request" => await TakePullRequestAsync(connection, message, now, token),
                "check_run" => await TakeCheckAsync(connection, GitHubMessages.CheckRun(message), now, token),
                "status" => await TakeCheckAsync(connection, GitHubMessages.Status(message), now, token),
                _ => reply,
            };
            connection.Heard(now);
            await unitOfWork.SaveChangesAsync(token);
        }, ct);
        return reply;

        async Task<GitHubReply> TakePullRequestAsync(RepositoryConnection from, System.Text.Json.JsonElement about, DateTimeOffset at, CancellationToken token)
        {
            if (GitHubMessages.PullRequest(about) is not { } facts)
                return new(GitHubAnswer.Unreadable, "This is not a pull request DevWeave can read.");
            if (GitHubMessages.IsFromFork(about))
                return new(GitHubAnswer.NotNeeded, "DevWeave does not show pull requests from forks, because anybody can open one.");

            var named = WorkReferences.Find(await work.ListWorkItemsAsync(from.TenantId, from.ProjectId, token), facts.Branch, facts.Title);
            if (await sourceControl.GetPullRequestAsync(from, facts.Number, token) is { } known)
                known.Update(facts, named);
            else
                sourceControl.Add(PullRequest.See(from, facts, named));
            await sourceControl.ForgetChecksAsync(from, at - KeepChecks, token);
            return new(GitHubAnswer.Taken, named.Count == 0
                ? "Taken, but no work is named in the branch or the title, so it is not shown anywhere."
                : $"Taken. It names {named.Count} {(named.Count == 1 ? "piece" : "pieces")} of work.");
        }

        async Task<GitHubReply> TakeCheckAsync(RepositoryConnection from, CheckFacts? facts, DateTimeOffset at, CancellationToken token)
        {
            if (facts is null)
                return new(GitHubAnswer.Unreadable, "This is not a test result DevWeave can read.");
            if (await sourceControl.GetCheckAsync(from, facts.Sha, facts.Suite, CommitCheck.ShortName(facts.Name), token) is { } known)
                known.Update(facts, at);
            else
                sourceControl.Add(CommitCheck.See(from, facts, at));
            return new(GitHubAnswer.Taken, "Taken.");
        }
    }
}
