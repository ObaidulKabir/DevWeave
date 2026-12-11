using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>Reads what GitHub sends. Only names, numbers, states and links are taken out of a message; nothing of the code is in it.</summary>
public static class GitHubMessages
{
    private const string SignaturePrefix = "sha256=";

    /// <summary>Whether whoever wrote the message knows the secret.</summary>
    public static bool IsSigned(byte[] body, string secret, string? signature)
    {
        if (signature is null || !signature.StartsWith(SignaturePrefix, StringComparison.Ordinal))
            return false;
        byte[] given;
        try
        {
            given = Convert.FromHexString(signature.AsSpan(SignaturePrefix.Length));
        }
        catch (FormatException)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body), given);
    }

    /// <summary>The message as JSON, or null. GitHub can also send it as a form, which is what its page offers first.</summary>
    public static JsonElement? Read(byte[] body, string? contentType)
    {
        try
        {
            if (contentType?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) != true)
                return Object(JsonSerializer.Deserialize<JsonElement>(body));
            const string field = "payload=";
            var payload = Encoding.UTF8.GetString(body).Split('&').FirstOrDefault(part => part.StartsWith(field, StringComparison.Ordinal));
            return payload is null ? null : Object(JsonSerializer.Deserialize<JsonElement>(WebUtility.UrlDecode(payload[field.Length..])));
        }
        catch (JsonException)
        {
            return null;
        }
        static JsonElement? Object(JsonElement element) => element.ValueKind == JsonValueKind.Object ? element : null;
    }

    public static string? RepositoryOf(JsonElement message) => Text(Part(message, "repository"), "full_name");

    /// <summary>
    /// Whether the branch is in another repository. Anybody can open such a pull request on a public repository and name any work
    /// in it, so it does not count.
    /// </summary>
    public static bool IsFromFork(JsonElement message) =>
        !string.Equals(Text(Part(Part(Part(message, "pull_request"), "head"), "repo"), "full_name"), RepositoryOf(message), StringComparison.OrdinalIgnoreCase);

    public static PullRequestFacts? PullRequest(JsonElement message)
    {
        var pullRequest = Part(message, "pull_request");
        var head = Part(pullRequest, "head");
        if (Number(pullRequest, "number") is not (> 0 and <= int.MaxValue) || Text(pullRequest, "title") is not { } title ||
            Text(head, "ref") is not { Length: <= 255 } branch || Sha(head, "sha") is not { } sha ||
            !DateTimeOffset.TryParse(Text(pullRequest, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var updatedAt))
            return null;
        var state = IsTrue(pullRequest, "merged") ? PullRequestState.Merged
            : Text(pullRequest, "state") == "closed" ? PullRequestState.Closed
            : IsTrue(pullRequest, "draft") ? PullRequestState.Draft
            : PullRequestState.Open;
        return new PullRequestFacts((int)Number(pullRequest, "number")!, title, branch, sha, state, updatedAt.ToUniversalTime());
    }

    /// <summary>GitHub lists at most this many commits of one push.</summary>
    private const int MostCommits = 2048;

    /// <summary>
    /// Something pushed to a branch. Null for a tag, for a branch that was deleted, and for what cannot be read. What people wrote
    /// in their commits is in the message as well; it is not read.
    /// </summary>
    public static PushFacts? Push(JsonElement message, DateTimeOffset now)
    {
        const string branches = "refs/heads/";
        if (Text(message, "ref") is not { } name || !name.StartsWith(branches, StringComparison.Ordinal) || name.Length - branches.Length is 0 or > 255 ||
            IsTrue(message, "deleted") || Sha(message, "after") is not { } sha || Part(message, "commits") is not { ValueKind: JsonValueKind.Array } list)
            return null;
        var commits = list.EnumerateArray().Where(commit => Sha(commit, "id") is not null).Select(commit => new PushedCommit(Sha(commit, "id")!, !IsFalse(commit, "distinct"),
            [.. Texts(commit, "added"), .. Texts(commit, "modified"), .. Texts(commit, "removed")])).ToArray();
        // When it was pushed, by GitHub's clock: the message itself can come much later. A time that has not come yet is not believed.
        var at = Number(Part(message, "repository"), "pushed_at") is { } seconds and > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : now;
        return new PushFacts(name[branches.Length..], sha, at < now ? at : now, commits, list.GetArrayLength() < MostCommits);
    }

    /// <summary>A test that runs on GitHub or in an app connected to it.</summary>
    public static CheckFacts? CheckRun(JsonElement message)
    {
        var run = Part(message, "check_run");
        if (Number(run, "id") is not { } id || Text(run, "name") is not { Length: > 0 } name || Sha(run, "head_sha") is not { } sha)
            return null;
        var result = Text(run, "status") != "completed" ? CheckResult.Running : Text(run, "conclusion") switch
        {
            "success" => CheckResult.Passed,
            "skipped" or "neutral" => CheckResult.Skipped,
            _ => CheckResult.Failed,
        };
        return new CheckFacts(sha, $"{Number(Part(run, "check_suite"), "id")}", name, id, result, Link(run, "html_url"));
    }

    /// <summary>The older way for a test service to say how a commit did.</summary>
    public static CheckFacts? Status(JsonElement message)
    {
        if (Number(message, "id") is not { } id || Text(message, "context") is not { Length: > 0 } name || Sha(message, "sha") is not { } sha)
            return null;
        var result = Text(message, "state") switch
        {
            "pending" => CheckResult.Running,
            "success" => CheckResult.Passed,
            _ => CheckResult.Failed,
        };
        return new CheckFacts(sha, "status", name, id, result, Link(message, "target_url"));
    }

    private static JsonElement? Part(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } parent && parent.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement? element, string name) => Part(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static long? Number(JsonElement? element, string name) =>
        Part(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : null;

    private static IEnumerable<string> Texts(JsonElement element, string name) =>
        Part(element, name) is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.String).Select(entry => entry.GetString()!) : [];

    private static bool IsFalse(JsonElement? element, string name) => Part(element, name) is { ValueKind: JsonValueKind.False };

    private static bool IsTrue(JsonElement? element, string name) => Part(element, name) is { ValueKind: JsonValueKind.True };

    private static string? Sha(JsonElement? element, string name) =>
        Text(element, name) is { Length: >= 40 and <= 64 } sha && sha.All(char.IsAsciiHexDigit) ? sha.ToLowerInvariant() : null;

    /// <summary>A test service chooses its own link, so anything that is not an ordinary web address is left out.</summary>
    private static string? Link(JsonElement? element, string name) =>
        Uri.TryCreate(Text(element, name), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null;
}
