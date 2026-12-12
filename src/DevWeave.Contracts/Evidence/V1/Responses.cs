using DevWeave.Domain.Evidence;

namespace DevWeave.Contracts.Evidence.V1;

/// <summary>A piece of evidence with its origin, time, type, integrity, criterion pin and governed review state (SRS PRO-006).</summary>
public sealed record EvidenceResponse(
    Guid Id,
    Guid TenantId,
    Guid ProjectId,
    Guid OriginActivityId,
    DateTimeOffset RecordedAt,
    string Type,
    string? IntegrityHash,
    Guid? RelatedArtifactId,
    Guid? CriterionItemId,
    Guid? CriterionRevisionId,
    string RelatedCriterion,
    EvidenceReviewState ReviewState,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    TestResultResponse? TestResult = null,
    GitHubConfirmationResponse? GitHub = null);

/// <summary>GitHub's own result for the commit a test result names: Passed, Failed, Running or NotReported (ADR-005).</summary>
public sealed record GitHubConfirmationResponse(string State, IReadOnlyList<string> Failed);

/// <summary>What an agent says it checked for a criterion, and the numbers behind it (ADR-005).</summary>
public sealed record TestResultResponse(
    Guid WorkItemId,
    string CriterionKey,
    bool Succeeded,
    string Checked,
    string Happened,
    string NotChecked,
    int Passed,
    int Failed,
    int Skipped,
    string? CommitSha,
    string? RunUrl);

/// <summary>Whether a claim is verified, together with the evidence records that drove the verdict (SRS PRO-006).</summary>
public sealed record ClaimVerificationResponse(
    Guid ClaimId,
    Guid ProjectId,
    bool IsVerified,
    IReadOnlyList<EvidenceResponse> Evidence);

/// <summary>A structured evidence error body with a machine-readable code.</summary>
public sealed record EvidenceError(string Code, string Message);
