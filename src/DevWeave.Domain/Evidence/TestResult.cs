namespace DevWeave.Domain.Evidence;

/// <summary>
/// What an agent says it checked for one criterion (ADR-005): plain words a person can read without a test log, and the
/// numbers behind them. It is the agent's word until an Owner or Admin accepts the evidence.
/// </summary>
public sealed record TestResult(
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
