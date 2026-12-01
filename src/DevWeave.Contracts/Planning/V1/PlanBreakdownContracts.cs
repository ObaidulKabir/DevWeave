namespace DevWeave.Contracts.Planning.V1;

/// <summary>One thing that looks weak in a plan's breakdown. Advisory: it never blocks a proposal.</summary>
public sealed record PlanBreakdownWarning(string Code, string Message, IReadOnlyList<string> Refs);

/// <summary>The shape of the work graph in a plan proposal.</summary>
/// <param name="Requirements">Knowledge items of a requirements.* type.</param>
/// <param name="RequirementsCovered">Requirements that at least one work item is linked to.</param>
/// <param name="DependencyEdges">How many "depends on" links the work items have between them.</param>
/// <param name="ReadyAtStart">Work items with no dependencies: what agents can start straight away.</param>
/// <param name="LongestChain">The most work items that must happen one after another.</param>
/// <param name="MaxParallel">The most work items that can run side by side at one level of the graph.</param>
public sealed record PlanBreakdownMetrics(
    int KnowledgeItems,
    int Requirements,
    int RequirementsCovered,
    int WorkItems,
    int DependencyEdges,
    int ReadyAtStart,
    int LongestChain,
    int MaxParallel);

/// <summary>
/// How well a plan proposal breaks requirements down into interdependent work. Levels maps each work item ref to
/// its depth in the graph (0 means no dependencies); CriticalPath is the longest chain, first to last.
/// </summary>
public sealed record PlanBreakdown(
    PlanBreakdownMetrics Metrics,
    IReadOnlyDictionary<string, int> Levels,
    IReadOnlyList<string> CriticalPath,
    IReadOnlyList<PlanBreakdownWarning> Warnings);
