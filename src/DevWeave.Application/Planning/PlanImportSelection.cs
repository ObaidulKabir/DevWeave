using DevWeave.Contracts.Planning.V1;

namespace DevWeave.Application.Planning;

/// <summary>
/// The items of a plan proposal an Owner chose to approve. The stored proposal stays immutable; a
/// selection only decides which parts of it are materialized. Anything not selected is declined, and the
/// proposal is decided once, so declined items are not left pending.
/// </summary>
public sealed record PlanImportSelection(
    IReadOnlyList<string>? KnowledgeRefs,
    IReadOnlyList<string>? WorkItemRefs,
    IReadOnlyList<string>? CodebaseTargetRefs)
{
    /// <summary>Null when the request selects nothing in particular, meaning the whole bundle is approved.</summary>
    public static PlanImportSelection? From(DecideInitialPlanProposalRequest? request) =>
        request is null || (request.KnowledgeRefs is null && request.WorkItemRefs is null && request.CodebaseTargetRefs is null)
            ? null
            : new PlanImportSelection(request.KnowledgeRefs, request.WorkItemRefs, request.CodebaseTargetRefs);

    /// <summary>
    /// Returns the part of <paramref name="payload"/> this selection approves. Connections follow the
    /// items they join: a relation or work link is kept only when both ends are kept, and a milestone is
    /// kept only when a kept work item uses it. A kept item whose structural parent or dependency is not
    /// kept is refused rather than silently re-parented.
    /// </summary>
    public InitialPlanProposalV1 Apply(InitialPlanProposalV1 payload)
    {
        var knowledge = Refs(KnowledgeRefs);
        var work = Refs(WorkItemRefs);
        var targets = Refs(CodebaseTargetRefs);

        RequireKnown(knowledge, payload.Knowledge.Select(k => k.Ref), "knowledge");
        RequireKnown(work, (payload.WorkItems ?? []).Select(w => w.Ref), "work item");
        RequireKnown(targets, (payload.CodebaseTargets ?? []).Select(t => t.Ref), "codebase target");

        if (knowledge.Count == 0)
            throw new ArgumentException("Select at least one knowledge item to approve, or reject the proposal.");

        var keptKnowledge = payload.Knowledge.Where(k => knowledge.Contains(k.Ref)).ToArray();

        var keptOutline = (payload.Outline ?? []).Where(n => knowledge.Contains(n.ItemRef)).ToArray();
        foreach (var node in keptOutline)
        {
            if (node.ParentRef is not null && !knowledge.Contains(node.ParentRef))
                throw new ArgumentException(
                    $"Knowledge item '{node.ItemRef}' sits under '{node.ParentRef}' in the outline; select the parent too.");
        }

        var keptRelations = (payload.Relations ?? [])
            .Where(r => knowledge.Contains(r.SourceRef) && knowledge.Contains(r.TargetRef))
            .ToArray();

        var keptWork = (payload.WorkItems ?? []).Where(w => work.Contains(w.Ref)).ToArray();
        foreach (var item in keptWork)
        {
            foreach (var dependency in item.DependsOnRefs ?? [])
            {
                if (!work.Contains(dependency))
                    throw new ArgumentException($"Work item '{item.Ref}' depends on '{dependency}'; select it too.");
            }
        }

        var usedMilestones = keptWork
            .Where(w => w.MilestoneRef is not null)
            .Select(w => w.MilestoneRef!)
            .ToHashSet(StringComparer.Ordinal);
        var keptMilestones = (payload.Milestones ?? []).Where(m => usedMilestones.Contains(m.Ref)).ToArray();

        var keptLinks = (payload.WorkLinks ?? [])
            .Where(l => work.Contains(l.WorkItemRef) && knowledge.Contains(l.KnowledgeRef))
            .ToArray();

        var keptTargets = (payload.CodebaseTargets ?? []).Where(t => targets.Contains(t.Ref)).ToArray();

        return payload with
        {
            Knowledge = keptKnowledge,
            Outline = keptOutline,
            Relations = keptRelations,
            Milestones = keptMilestones,
            WorkItems = keptWork,
            WorkLinks = keptLinks,
            CodebaseTargets = keptTargets,
        };
    }

    private static HashSet<string> Refs(IReadOnlyList<string>? refs) =>
        new(refs ?? [], StringComparer.Ordinal);

    private static void RequireKnown(HashSet<string> selected, IEnumerable<string> available, string kind)
    {
        var known = available.ToHashSet(StringComparer.Ordinal);
        var unknown = selected.FirstOrDefault(r => !known.Contains(r));
        if (unknown is not null)
            throw new ArgumentException($"Unknown {kind} ref '{unknown}' in the selection.");
    }
}
