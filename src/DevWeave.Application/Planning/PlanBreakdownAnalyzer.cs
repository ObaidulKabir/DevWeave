using DevWeave.Contracts.Planning.V1;

namespace DevWeave.Application.Planning;

/// <summary>
/// Reads a plan proposal and reports how well it breaks requirements down into interdependent work: how deep and
/// wide the dependency graph is, what an agent could start right away, and where the breakdown looks thin. It
/// changes nothing and refuses nothing; hard errors (cycles, unknown refs) are caught earlier by validation. The
/// aim is feedback for the planning agent while it can still improve the plan, and for the owner reviewing it.
/// </summary>
public static class PlanBreakdownAnalyzer
{
    /// <summary>A work description shorter than this is unlikely to say what done looks like.</summary>
    private const int MinDescriptionLength = 30;

    /// <summary>Below this many work items a chain being most of the plan is not worth a warning.</summary>
    private const int SequentialWarningThreshold = 6;

    /// <summary>More dependencies than this on one item is a wide join that is hard to schedule.</summary>
    private const int WideJoinThreshold = 6;

    public static PlanBreakdown Analyze(InitialPlanProposalV1 payload)
    {
        var knowledge = payload.Knowledge ?? Array.Empty<PlanImportKnowledgeDraftV1>();
        var work = (payload.WorkItems ?? Array.Empty<PlanImportWorkItemDraftV1>())
            .GroupBy(w => w.Ref, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
        var links = payload.WorkLinks ?? Array.Empty<PlanImportWorkLinkDraftV1>();

        var known = work.Select(w => w.Ref).ToHashSet(StringComparer.Ordinal);
        var dependsOn = work.ToDictionary(
            w => w.Ref,
            w => (IReadOnlyList<string>)(w.DependsOnRefs ?? Array.Empty<string>())
                .Where(known.Contains).Distinct(StringComparer.Ordinal).ToArray(),
            StringComparer.Ordinal);
        var dependents = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (_, deps) in dependsOn)
        {
            foreach (var dep in deps)
                dependents[dep] = dependents.GetValueOrDefault(dep) + 1;
        }

        var levels = ComputeLevels(work, dependsOn);
        var edges = dependsOn.Values.Sum(d => d.Count);
        var readyAtStart = levels.Values.Count(l => l == 0);
        var longestChain = work.Count == 0 ? 0 : levels.Values.Max() + 1;
        var maxParallel = work.Count == 0 ? 0 : levels.Values.GroupBy(l => l).Max(g => g.Count());
        var criticalPath = CriticalPath(work, dependsOn, levels);

        var linkedWork = links.Select(l => l.WorkItemRef).ToHashSet(StringComparer.Ordinal);
        var linkedKnowledge = links.Select(l => l.KnowledgeRef).ToHashSet(StringComparer.Ordinal);
        var requirements = knowledge
            .Where(k => k.TypeId.StartsWith("requirements.", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var covered = requirements.Count(r => linkedKnowledge.Contains(r.Ref));

        var warnings = new List<PlanBreakdownWarning>();

        if (work.Count == 0)
        {
            warnings.Add(new("no-work",
                "The plan has no work items, so there is nothing for agents to claim. Break the requirements down into work items.",
                Array.Empty<string>()));
        }
        else
        {
            if (work.Count >= 3 && edges == 0)
            {
                warnings.Add(new("flat-plan",
                    $"{work.Count} work items but no dependencies between them, so nothing says what must come first. " +
                    "Add dependsOnRefs wherever one item needs another finished.",
                    Array.Empty<string>()));
            }

            var unlinked = work.Where(w => !linkedWork.Contains(w.Ref)).Select(w => w.Ref).ToArray();
            if (unlinked.Length > 0)
            {
                warnings.Add(new("work-without-requirement",
                    $"{unlinked.Length} work item(s) are not linked to any knowledge item, so it is unclear which requirement they deliver. Add workLinks.",
                    unlinked));
            }

            if (edges > 0)
            {
                var isolated = work
                    .Where(w => dependsOn[w.Ref].Count == 0 && !dependents.ContainsKey(w.Ref))
                    .Select(w => w.Ref)
                    .ToArray();
                if (isolated.Length > 0)
                {
                    warnings.Add(new("isolated-work",
                        $"{isolated.Length} work item(s) neither depend on anything nor are depended on, in a plan that otherwise has dependencies. " +
                        "Confirm they really are independent.",
                        isolated));
                }
            }

            if (work.Count >= SequentialWarningThreshold && longestChain * 4 >= work.Count * 3)
            {
                warnings.Add(new("mostly-sequential",
                    $"The longest chain is {longestChain} of {work.Count} work items, so agents would mostly wait on each other. " +
                    "Split work so independent parts can run in parallel.",
                    criticalPath));
            }

            var wide = work.Where(w => dependsOn[w.Ref].Count > WideJoinThreshold).Select(w => w.Ref).ToArray();
            if (wide.Length > 0)
            {
                warnings.Add(new("wide-join",
                    $"{wide.Length} work item(s) wait on more than {WideJoinThreshold} others. Consider an integration step that groups them.",
                    wide));
            }

            var thin = work.Where(w => (w.Description ?? string.Empty).Trim().Length < MinDescriptionLength).Select(w => w.Ref).ToArray();
            if (thin.Length > 0)
            {
                warnings.Add(new("thin-work-description",
                    $"{thin.Length} work item(s) have a very short description. Say what is delivered and how it is checked.",
                    thin));
            }
        }

        var uncovered = requirements.Where(r => !linkedKnowledge.Contains(r.Ref)).Select(r => r.Ref).ToArray();
        if (uncovered.Length > 0)
        {
            warnings.Add(new("uncovered-requirement",
                $"{uncovered.Length} requirement(s) have no work linked to them, so nothing delivers them.",
                uncovered));
        }

        return new PlanBreakdown(
            new PlanBreakdownMetrics(
                knowledge.Count, requirements.Count, covered, work.Count, edges, readyAtStart, longestChain, maxParallel),
            levels,
            criticalPath,
            warnings);
    }

    /// <summary>Depth of each work item: 0 with no dependencies, otherwise one more than its deepest dependency.</summary>
    private static Dictionary<string, int> ComputeLevels(
        IReadOnlyList<PlanImportWorkItemDraftV1> work,
        IReadOnlyDictionary<string, IReadOnlyList<string>> dependsOn)
    {
        var levels = new Dictionary<string, int>(StringComparer.Ordinal);

        int Level(string item, HashSet<string> path)
        {
            if (levels.TryGetValue(item, out var known))
                return known;
            // A cycle is refused by validation before this runs; the guard keeps the analyzer safe on any input.
            if (!path.Add(item))
                return 0;
            var deps = dependsOn[item];
            var level = deps.Count == 0 ? 0 : deps.Max(d => Level(d, path)) + 1;
            path.Remove(item);
            levels[item] = level;
            return level;
        }

        foreach (var item in work)
            Level(item.Ref, new HashSet<string>(StringComparer.Ordinal));
        return levels;
    }

    /// <summary>The longest dependency chain, from the item that can start first to the one that finishes last.</summary>
    private static IReadOnlyList<string> CriticalPath(
        IReadOnlyList<PlanImportWorkItemDraftV1> work,
        IReadOnlyDictionary<string, IReadOnlyList<string>> dependsOn,
        IReadOnlyDictionary<string, int> levels)
    {
        if (work.Count == 0)
            return Array.Empty<string>();

        var path = new List<string>();
        var current = work.First(w => levels[w.Ref] == levels.Values.Max()).Ref;
        var guard = 0;
        while (guard++ <= work.Count)
        {
            path.Add(current);
            var deps = dependsOn[current];
            if (deps.Count == 0)
                break;
            current = deps.First(d => levels[d] == deps.Max(x => levels[x]));
        }

        path.Reverse();
        return path;
    }
}
