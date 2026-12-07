using DevWeave.Domain.Coordination;
using DevWeave.Domain.Lifecycle;

namespace DevWeave.Domain.Planning;

/// <summary>
/// Decides which open work packages may continue on a newly locked plan version.
/// A package continues only when every revision it implements is still in that version,
/// none of those items is in the impact closure, and its work does not wait on affected work.
/// Uncertainty stays stopped.
/// </summary>
public static class UnaffectedWorkSelection
{
    public static HashSet<Guid> ItemClosure(
        IReadOnlySet<Guid> seedItemIds,
        IEnumerable<(Guid Source, Guid Target, string Code, bool Active)> edges)
    {
        var closure = new HashSet<Guid>(seedItemIds);
        var pending = new Queue<Guid>(seedItemIds);
        var relevant = edges
            .Where(edge => edge.Active && ImpactRelationCodes.Closure.Contains(edge.Code))
            .ToArray();
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            foreach (var edge in relevant)
            {
                var neighbor = edge.Source == current ? edge.Target : edge.Target == current ? edge.Source : Guid.Empty;
                if (neighbor != Guid.Empty && closure.Add(neighbor))
                    pending.Enqueue(neighbor);
            }
        }

        return closure;
    }

    public static bool ScopeSurvives(
        WorkPackage package,
        Guid newBaselineId,
        IReadOnlySet<Guid> newRevisionIds,
        IReadOnlySet<Guid> affectedItemIds,
        IReadOnlyDictionary<Guid, Guid> revisionItemIds)
    {
        if (!package.IsOpen || package.BaselineId == newBaselineId || package.IsUnscoped)
            return false;
        if (package.ScopeRevisionIds.Count == 0)
            return false;

        foreach (var revisionId in package.ScopeRevisionIds)
        {
            if (!newRevisionIds.Contains(revisionId))
                return false;
            if (!revisionItemIds.TryGetValue(revisionId, out var itemId) || affectedItemIds.Contains(itemId))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Drops candidates that wait, directly or through other candidates, on work that is staying stopped.
    /// </summary>
    public static List<WorkPackage> WithoutWorkWaitingOn(
        IReadOnlyList<WorkPackage> candidates,
        IReadOnlyList<WorkPackage> stopped,
        IReadOnlyList<WorkItemDependency> dependencies)
    {
        var blockedWork = new HashSet<Guid>(stopped.SelectMany(package => package.ScopeWorkItemIds));
        var remaining = candidates.ToList();
        bool moved;
        do
        {
            moved = false;
            foreach (var package in remaining.ToArray())
            {
                var waits = package.ScopeWorkItemIds.Any(workId => dependencies.Any(dependency =>
                    dependency.WorkItemId.Value == workId && blockedWork.Contains(dependency.DependsOnId.Value)));
                if (!waits)
                    continue;
                remaining.Remove(package);
                foreach (var workId in package.ScopeWorkItemIds)
                    blockedWork.Add(workId);
                moved = true;
            }
        }
        while (moved);

        return remaining;
    }
}
