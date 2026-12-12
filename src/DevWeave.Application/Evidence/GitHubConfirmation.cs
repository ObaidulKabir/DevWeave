using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using EvidenceRecord = DevWeave.Domain.Evidence.Evidence;

namespace DevWeave.Application.Evidence;

/// <summary>What GitHub told about the commit a test result names. It accepts nothing: it is shown beside what the agent said.</summary>
public sealed record GitHubSays(string State, IReadOnlyList<string> Failed);

/// <summary>
/// Looks up GitHub's own test results for the commits that test results name (ADR-005). Nothing is said when no repository is
/// connected. "NotReported" means GitHub is connected and has told nothing about that commit, which is not a failure.
/// </summary>
public sealed class GitHubConfirmation(ISourceControlRepository sourceControl)
{
    private const int FullSha = 40;

    public async Task<IReadOnlyDictionary<Guid, GitHubSays>> ForAsync(
        TenantId tenantId, ProjectId projectId, IReadOnlyList<EvidenceRecord> records, CancellationToken ct = default)
    {
        var named = records.Where(record => record.TestResult is not null).ToList();
        var said = new Dictionary<Guid, GitHubSays>();
        if (named.Count == 0)
            return said;

        var connected = (await sourceControl.ListConnectionsAsync(tenantId, projectId, ct)).Where(connection => connection.IsConnected)
            .Select(connection => connection.Id).ToHashSet();
        if (connected.Count == 0)
            return said;

        var shas = named.Select(record => Sha(record)).OfType<string>().Distinct().ToArray();
        var told = shas.Length == 0 ? Array.Empty<CommitCheck>() : await sourceControl.ListChecksAsync(tenantId, projectId, shas, ct);
        var checks = told.Where(check => connected.Contains(check.ConnectionId)).ToLookup(check => check.Sha, StringComparer.OrdinalIgnoreCase);
        foreach (var record in named)
        {
            var found = Sha(record) is { } sha ? checks[sha].ToList() : [];
            var failed = found.Where(check => check.Result == CheckResult.Failed).Select(check => check.Name).Order(StringComparer.Ordinal).ToArray();
            var state = failed.Length > 0 ? "Failed"
                : found.Any(check => check.Result == CheckResult.Running) ? "Running"
                : found.Any(check => check.Result == CheckResult.Passed) ? "Passed"
                : "NotReported";
            said[record.Id.Value] = new GitHubSays(state, failed);
        }

        return said;
    }

    // Only a full commit id can be matched without guessing which commit was meant.
    private static string? Sha(EvidenceRecord record) =>
        record.TestResult?.CommitSha is { Length: FullSha } sha ? sha.ToLowerInvariant() : null;
}
