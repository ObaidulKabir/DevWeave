using DevWeave.Domain.Coordination;
using DevWeave.Domain.Lifecycle;

namespace DevWeave.Domain.Planning;

/// <summary>What a new plan version does to one piece of work that is going on.</summary>
public enum WorkEffect
{
    /// <summary>It goes on as it is.</summary>
    GoesOn,

    /// <summary>It goes on as it is, and its agent is asked to check that it still fits.</summary>
    GoesOnAndChecks,

    /// <summary>What it builds changed. It goes on once its agent has read the new text.</summary>
    ReadsAgain,

    /// <summary>It stops until an Owner or Admin decides.</summary>
    Stops,
}

/// <summary>The effect on one piece of work, and the items of the plan that cause it.</summary>
public sealed record WorkEffectFinding(WorkPackage Work, WorkEffect Effect, WorkEffectCause Cause, IReadOnlyList<Guid> Items);

public enum WorkEffectCause
{
    NothingChanged,
    Changed,
    NoLongerInPlan,
    DependsOnChange,
    NamesNothing,
    WaitsForStoppedWork,
}

/// <summary>The items of the plan that differ between two versions.</summary>
public sealed record PlanItemChanges(IReadOnlySet<Guid> Changed, IReadOnlySet<Guid> Withdrawn, IReadOnlySet<Guid> Added)
{
    public bool Any => Changed.Count + Withdrawn.Count + Added.Count > 0;
}

/// <summary>
/// Decides what happens to work when a new plan version is locked. The preview and the lock both ask here, so what a person reads
/// before locking is what happens.
/// </summary>
public static class PlanChangeEffects
{
    public static IReadOnlyList<WorkEffectFinding> Of(
        PlanVersionKind kind,
        IReadOnlyList<WorkPackage> goingOn,
        Func<WorkPackage, IReadOnlyCollection<Guid>> builds,
        PlanItemChanges changes,
        IEnumerable<(Guid Source, Guid Target, string Code, bool Active)> relations,
        IReadOnlyList<WorkItemDependency> dependencies)
    {
        var strict = kind == PlanVersionKind.Major;
        // Something new reaches nobody by itself. In a new direction it may, so there what depends on it stops as well.
        var origins = changes.Changed.Concat(changes.Withdrawn).Concat(strict ? changes.Added : Enumerable.Empty<Guid>()).ToHashSet();
        var reached = Dependents(origins, relations);

        WorkEffectFinding Describe(WorkPackage work)
        {
            var items = builds(work);
            if (items.Where(changes.Withdrawn.Contains).ToArray() is { Length: > 0 } gone)
                return new(work, WorkEffect.Stops, WorkEffectCause.NoLongerInPlan, gone);
            if (items.Where(changes.Changed.Contains).ToArray() is { Length: > 0 } changed)
                return new(work, strict ? WorkEffect.Stops : WorkEffect.ReadsAgain, WorkEffectCause.Changed, changed);
            if (items.Count == 0 && (strict || origins.Count > 0))
                return new(work, strict ? WorkEffect.Stops : WorkEffect.GoesOnAndChecks, WorkEffectCause.NamesNothing, []);
            if (items.Where(reached.ContainsKey).Select(item => reached[item]).Distinct().ToArray() is { Length: > 0 } causes)
                return new(work, strict ? WorkEffect.Stops : WorkEffect.GoesOnAndChecks, WorkEffectCause.DependsOnChange, causes);
            return new(work, WorkEffect.GoesOn, WorkEffectCause.NothingChanged, []);
        }

        var findings = goingOn.Select(Describe).ToList();
        return strict ? StopWhatWaits(findings, dependencies) : findings;
    }

    /// <summary>
    /// The items that depend on a changed one, directly or through others, each with the change it was first reached from. A relation
    /// reads from the item that depends to the item it depends on, so a change is followed from its target to its source, never back.
    /// </summary>
    public static IReadOnlyDictionary<Guid, Guid> Dependents(
        IReadOnlySet<Guid> changed,
        IEnumerable<(Guid Source, Guid Target, string Code, bool Active)> relations)
    {
        var dependents = relations
            .Where(relation => relation.Active && ImpactRelationCodes.Closure.Contains(relation.Code))
            .ToLookup(relation => relation.Target, relation => relation.Source);
        var reached = new Dictionary<Guid, Guid>();
        var pending = new Queue<(Guid Item, Guid Origin)>(changed.Select(item => (item, item)));
        while (pending.TryDequeue(out var next))
        {
            foreach (var dependent in dependents[next.Item])
            {
                if (!changed.Contains(dependent) && reached.TryAdd(dependent, next.Origin))
                    pending.Enqueue((dependent, next.Origin));
            }
        }

        return reached;
    }

    /// <summary>Work that waits, directly or through other work, for work that stops has nothing to build on either.</summary>
    private static List<WorkEffectFinding> StopWhatWaits(List<WorkEffectFinding> findings, IReadOnlyList<WorkItemDependency> dependencies)
    {
        var waitsFor = dependencies.ToLookup(dependency => dependency.WorkItemId.Value, dependency => dependency.DependsOnId.Value);
        var stopped = findings.Where(finding => finding.Effect == WorkEffect.Stops).SelectMany(finding => finding.Work.ScopeWorkItemIds).ToHashSet();
        bool more;
        do
        {
            more = false;
            for (var index = 0; index < findings.Count; index++)
            {
                var finding = findings[index];
                if (finding.Effect == WorkEffect.Stops || !finding.Work.ScopeWorkItemIds.Any(item => waitsFor[item].Any(stopped.Contains)))
                    continue;
                findings[index] = finding with { Effect = WorkEffect.Stops, Cause = WorkEffectCause.WaitsForStoppedWork, Items = [] };
                stopped.UnionWith(finding.Work.ScopeWorkItemIds);
                more = true;
            }
        }
        while (more);

        return findings;
    }
}
