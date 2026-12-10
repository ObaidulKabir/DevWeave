using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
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
/// A message never changes the work itself: people read what GitHub says and decide. The branch name and the title are written by
/// people, so they pass the same content policy as everything else that comes in before DevWeave keeps them or looks for work in them.
/// </summary>
public sealed class ReceiveGitHubMessage(
    ISourceControlRepository sourceControl,
    IWorkPlanningRepository work,
    ISecretProtector protector,
    IContentInspector inspector,
    WatchPushes pushes,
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
                "push" => await TakePushAsync(connection, message, now, token),
                _ => reply,
            };
            connection.Heard(now);
            await unitOfWork.SaveChangesAsync(token);
        }, ct);
        return reply;

        async Task<GitHubReply> TakePushAsync(RepositoryConnection from, System.Text.Json.JsonElement about, DateTimeOffset at, CancellationToken token)
        {
            from.HeardPush(at);
            if (await pushes.RulesAsync(from, token) is not { } rules)
                return new(GitHubAnswer.NotNeeded, "This project has no rule about pushes, so DevWeave keeps nothing of it.");
            if (GitHubMessages.Push(about, at) is not { } push)
                return new(GitHubAnswer.NotNeeded, "DevWeave only looks at what is pushed to a branch.");
            return await RefusedAsync(push.Branch, token) is { } refused
                ? new(GitHubAnswer.Taken, $"Taken, but its branch name did not pass DevWeave's content policy ({refused}), so nothing of it is kept.")
                : new(GitHubAnswer.Taken, await pushes.LookAsync(from, rules, push, token));
        }

        async Task<GitHubReply> TakePullRequestAsync(RepositoryConnection from, System.Text.Json.JsonElement about, DateTimeOffset at, CancellationToken token)
        {
            if (GitHubMessages.PullRequest(about) is not { } facts)
                return new(GitHubAnswer.Unreadable, "This is not a pull request DevWeave can read.");
            if (GitHubMessages.IsFromFork(about))
                return new(GitHubAnswer.NotNeeded, "DevWeave does not show pull requests from forks, because anybody can open one.");

            // A title is only read where people allowed it. If the branch name does not pass, the title is not kept either, and no
            // work is found: what is left is a number and a state.
            var branchRefused = await RefusedAsync(facts.Branch, token);
            var titleRefused = from.PullRequestTitles && branchRefused is null ? await RefusedAsync(facts.Title, token) : null;
            var readTitle = from.PullRequestTitles && branchRefused is null && titleRefused is null;
            var kept = facts with { Branch = branchRefused is null ? facts.Branch : string.Empty, Title = readTitle ? facts.Title : string.Empty };
            IReadOnlyList<WorkItemId> named = branchRefused is not null ? []
                : WorkReferences.Find(await work.ListWorkItemsAsync(from.TenantId, from.ProjectId, token), readTitle ? new[] { kept.Branch, kept.Title } : new[] { kept.Branch });
            if (await sourceControl.GetPullRequestAsync(from, facts.Number, token) is { } known)
                known.Update(kept, named);
            else
                sourceControl.Add(PullRequest.See(from, kept, named));
            await sourceControl.ForgetChecksAsync(from, at - KeepChecks, token);

            if (branchRefused is not null)
                return new(GitHubAnswer.Taken, "Taken, but its branch name did not pass DevWeave's content policy " +
                    $"({branchRefused}), so neither the branch name nor the title is kept, and no work is found from it. Rename the branch without it.");
            var where = readTitle ? "the branch name or the title" : "the branch name";
            var found = named.Count == 0
                ? $"no work is named in {where}, so it is not shown anywhere."
                : $"it names {named.Count} {(named.Count == 1 ? "piece" : "pieces")} of work in {where}.";
            var title = titleRefused is not null
                ? $" Its title did not pass DevWeave's content policy ({titleRefused}), so it is not kept and work is found by the branch name only."
                : from.PullRequestTitles ? "" : " This project does not let DevWeave read pull request titles.";
            return new(GitHubAnswer.Taken, $"Taken, and {found}{title}");
        }

        // Why the content policy does not let DevWeave keep the text, or null when it does.
        async Task<string?> RefusedAsync(string text, CancellationToken token)
        {
            var inspection = await inspector.InspectAsync(string.Empty, "text/plain", System.Text.Encoding.UTF8.GetBytes(text), token);
            return inspection.Verdict == ContentVerdict.Allow ? null
                : inspection.Reasons.Count > 0 ? string.Join(" ", inspection.Reasons) : inspection.Verdict.ToString();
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
