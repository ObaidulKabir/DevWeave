using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Domain.Activities;
using DevWeave.Domain.Evidence;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using EvidenceRecord = DevWeave.Domain.Evidence.Evidence;

namespace DevWeave.Application.Evidence;

/// <summary>
/// An agent records what it checked for one acceptance criterion of work it built (ADR-005). The criterion has to be in a
/// requirement the work is linked to, at the revision a person approved for it. It creates the claim the evidence belongs to,
/// and leaves it unreviewed: only an Owner or Admin accepts it.
/// </summary>
public sealed class RecordTestResult(
    IPlanDesignRepository plans,
    IKnowledgeRevisionRepository revisions,
    IActivityRepository activities,
    IEvidenceRepository evidence,
    IContentInspector inspector,
    IUnitOfWork unitOfWork)
{
    private const int MaxWords = 1_000;

    public async Task<EvidenceRecord> ExecuteAsync(
        AuthorizedScope scope,
        WorkItem work,
        Guid criterionItemId,
        TestResult result,
        CancellationToken ct = default)
    {
        if (work.ReportedBy != scope.ActorId ||
            work.ReportedState is not (ReportedExecutionState.InProgress or ReportedExecutionState.Completed))
            throw new UnauthorizedTenantException("You record a result only for work you took and are building or finished.");

        if (result.Passed < 0 || result.Failed < 0 || result.Skipped < 0)
            throw new ArgumentException("Test counts cannot be negative.");
        if (result.Succeeded && result.Failed > 0)
            throw new ArgumentException("A result with failed tests did not succeed. Record it as failed.");
        foreach (var (name, words) in new[] { ("checked", result.Checked), ("happened", result.Happened), ("notChecked", result.NotChecked) })
        {
            if (string.IsNullOrWhiteSpace(words))
                throw new ArgumentException($"Say in plain words what was {(name == "happened" ? "the outcome" : name)}: '{name}' is empty.");
            if (words.Length > MaxWords)
                throw new ArgumentException($"'{name}' is longer than {MaxWords} characters. A person reads it: keep it short.");
        }

        if (result.RunUrl is { } url && !(Uri.TryCreate(url, UriKind.Absolute, out var run) && run.Scheme == Uri.UriSchemeHttps))
            throw new ArgumentException("runUrl has to be an https address.");

        var inspection = await inspector.InspectAsync(string.Empty, "application/json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(result)), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ConflictException("The result holds source code or a secret. Say what happened in words instead.");

        var link = (await plans.ListLinksAsync(scope.TenantId, scope.ProjectId!, ct))
            .FirstOrDefault(entry => entry.WorkItemId == work.Id && entry.KnowledgeItemId.Value == criterionItemId)
            ?? throw new ConflictException("That item is not one the work builds. Read get_implementation_bundle for its requirements and their ids.");
        var revision = await revisions.GetByIdAsync(scope.TenantId, link.RevisionId, ct)
            ?? throw new NotFoundException("The approved revision of the requirement was not found.");
        var statement = CriterionStatement(revision.Content, result.CriterionKey)
            ?? throw new ConflictException($"The approved requirement has no acceptance criterion '{result.CriterionKey}'.");

        var now = DateTimeOffset.UtcNow;
        var claim = Activity.Create(
            scope.TenantId, scope.ProjectId!, ActivityType.Claim, scope.ActorId, $"Test result for {work.Key}, {result.CriterionKey}",
            ActivityStatus.Completed, now, now, correlationId: null, reason: null, reference: null, inputs: [], outputs: []);
        await activities.AddAsync(claim, ct);

        var display = $"{result.CriterionKey}: {statement}";
        var record = EvidenceRecord.Create(
            scope.TenantId, scope.ProjectId!, claim.Id, "test-result", integrityHash: null, relatedArtifactId: null,
            new KnowledgeItemId(criterionItemId), link.RevisionId, display.Length > 200 ? display[..197] + "..." : display,
            result with { WorkItemId = work.Id.Value });
        await evidence.AddAsync(record, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return record;
    }

    private static string? CriterionStatement(string? content, string key)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;
        using var document = JsonDocument.Parse(content);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("acceptanceCriteria", out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("id", out var id) &&
                string.Equals(id.GetString(), key, StringComparison.OrdinalIgnoreCase) &&
                entry.TryGetProperty("statement", out var statement))
                return statement.GetString();
        }

        return null;
    }
}
