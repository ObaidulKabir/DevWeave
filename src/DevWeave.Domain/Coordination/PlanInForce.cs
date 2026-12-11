using DevWeave.Domain.Planning;

namespace DevWeave.Domain.Coordination;

/// <summary>
/// The plan version that applies now, and the older work it lets go on (rule 4 of docs/control-plane-rules.md). Work keeps the
/// version it was made under. It goes on under a newer one when that one holds the same revisions, or when the lock said so on record.
/// </summary>
public sealed class PlanInForce
{
    private readonly HashSet<Guid> _same;
    private readonly Dictionary<WorkPackageId, PlanRebaseDecision> _carried;

    public PlanInForce(PlanBaseline? current, IReadOnlyCollection<PlanBaseline> versions, IEnumerable<PlanRebaseDecision> carried)
    {
        Current = current;
        _same = current is null
            ? []
            : versions.Where(version => version.Id == current.Id || PlanRevisionSets.Equal(version.ApprovedRevisionIds, current.ApprovedRevisionIds))
                .Select(version => version.Id.Value).ToHashSet();
        _carried = carried.Where(decision => decision.GoesOnUnder is { } version && _same.Contains(version))
            .GroupBy(decision => decision.WorkPackageId)
            .ToDictionary(group => group.Key, group => group.MaxBy(decision => decision.AuthorizedAt)!);
    }

    public PlanBaseline? Current { get; }

    /// <summary>Whether a version says the same as the one that applies now.</summary>
    public bool Serves(Guid baselineId) => _same.Contains(baselineId);

    public bool Holds(WorkPackage work) => Current is null || Serves(work.BaselineId) || _carried.ContainsKey(work.Id);

    /// <summary>A campaign goes on while its version says the same as the current one, or while some of its work was let go on.</summary>
    public bool Holds(ExecutionCampaign campaign, IEnumerable<WorkPackage> work) =>
        Current is null || Serves(campaign.BaselineId) || work.Any(package => package.CampaignId == campaign.Id && _carried.ContainsKey(package.Id));

    /// <summary>What an agent should look at, because something its work depends on changed. Null when there is nothing.</summary>
    public string? NoteFor(WorkPackage work) =>
        _carried.TryGetValue(work.Id, out var decision) && decision.AsksToCheck ? decision.Reason : null;
}
