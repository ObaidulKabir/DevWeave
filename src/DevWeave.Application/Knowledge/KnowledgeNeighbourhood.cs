using System.Text;
using System.Text.RegularExpressions;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Knowledge.V1;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Knowledge;

/// <summary>
/// What the rest of the project says around one Knowledge item, written out for the DevWeave assistant: why it was
/// proposed, where it sits in the plan, what it is related to, the work built from it, and other items that use the
/// words a reviewer asked about. An item above the classification limit is left out entirely, with only a count, and
/// the text stays within a size cap so one answer never sends a whole large project to the provider.
/// </summary>
public sealed partial class KnowledgeNeighbourhood(
    IKnowledgeItemRepository items,
    IKnowledgeRevisionRepository revisions,
    IPlanDesignRepository plans,
    IRelationshipRepository relationships,
    IWorkPlanningRepository work,
    IKnowledgeSearchRepository search)
{
    public const int MaxChars = 30_000;
    public const int MaxContentChars = 2_000;
    private const int MaxListed = 15;
    private const int MaxSearchHits = 5;

    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "about", "after", "also", "been", "before", "being", "both", "could", "does", "doing", "done", "each", "from",
        "have", "here", "into", "just", "like", "make", "more", "most", "must", "need", "only", "other", "over", "same",
        "should", "some", "such", "than", "that", "their", "them", "then", "there", "these", "they", "this", "those",
        "through", "what", "when", "where", "which", "while", "will", "with", "would", "your", "item", "items",
    };

    public async Task<string> DescribeAsync(TenantId tenant, KnowledgeItem item, Classification ceiling, string question,
        CancellationToken ct = default)
    {
        var project = item.ProjectId;
        var byId = (await items.ListByProjectAsync(tenant, project, ct)).ToDictionary(i => i.Id);
        var text = new Budget(MaxChars);
        var included = new HashSet<KnowledgeItemId> { item.Id };
        var hidden = new HashSet<KnowledgeItemId>();

        KnowledgeItem? Visible(KnowledgeItemId id)
        {
            if (!byId.TryGetValue(id, out var other))
                return null;
            if (other.Classification > ceiling)
            {
                hidden.Add(id);
                return null;
            }
            return other;
        }

        async Task<bool> AddItemAsync(string lead, KnowledgeItem other)
        {
            included.Add(other.Id);
            var content = other.CurrentRevisionId is { } revisionId
                ? (await revisions.GetByIdAsync(tenant, revisionId, ct))?.Content
                : null;
            return text.Add($"{lead}{other.Key}: {other.Title} (type {other.TypeId}, {other.ReviewState})\n" +
                (string.IsNullOrWhiteSpace(other.Description) ? "" : $"  Description: {Clip(other.Description, 500)}\n") +
                (string.IsNullOrWhiteSpace(content) ? "  No content yet.\n" : $"  Content: {Clip(content, MaxContentChars)}\n"));
        }

        var proposals = await plans.ListProposalsAsync(tenant, project, ct);
        var proposal = proposals.FirstOrDefault(p => p.ResolvedItemId == item.Id)
            ?? proposals.FirstOrDefault(p => p.Key == item.Key && p.Status == PlanProposalStatus.Proposed);
        if (!string.IsNullOrWhiteSpace(proposal?.Rationale))
            text.Add($"## Why it was proposed\n{Clip(proposal.Rationale, MaxContentChars)}\n\n");

        var nodes = await plans.ListNodesAsync(tenant, project, ct);
        var node = nodes.FirstOrDefault(n => n.ItemId == item.Id);
        text.Add("## Where it sits in the plan\n");
        if (node is null)
        {
            text.Add("It is not part of the plan outline yet.\n");
        }
        else
        {
            if (node.ParentItemId is null)
                text.Add("It is the root of the plan.\n");
            else if (Visible(node.ParentItemId) is { } parent)
                await AddItemAsync("Part of ", parent);

            var children = nodes.Where(n => n.ParentItemId == item.Id).OrderBy(n => n.Position).ToArray();
            if (children.Length == 0)
                text.Add("Nothing is broken down underneath it yet.\n");
            foreach (var child in children.Take(MaxListed))
            {
                if (Visible(child.ItemId) is { } visibleChild && !await AddItemAsync("Broken down into ", visibleChild))
                    break;
            }

            var siblings = nodes
                .Where(n => n.ParentItemId == node.ParentItemId && n.ParentItemId is not null && n.ItemId != item.Id)
                .OrderBy(n => n.Position)
                .Select(n => Visible(n.ItemId))
                .OfType<KnowledgeItem>()
                .Take(MaxListed)
                .ToArray();
            if (siblings.Length > 0)
                text.Add($"Alongside it under the same parent: {string.Join("; ", siblings.Select(s => $"{s.Key}: {s.Title}"))}\n");
        }
        text.Add("\n");

        var edges = (await relationships.ListOutgoingAsync(tenant, item.Id, ct))
            .Concat(await relationships.ListIncomingAsync(tenant, item.Id, ct))
            .Where(r => r.Status == RelationshipStatus.Active)
            .DistinctBy(r => r.Id)
            .ToArray();
        if (edges.Length > 0)
        {
            text.Add("## Related items\n");
            foreach (var edge in edges.Take(MaxListed))
            {
                var outgoing = edge.SourceItemId == item.Id;
                if (Visible(outgoing ? edge.TargetItemId : edge.SourceItemId) is not { } other)
                    continue;
                var lead = outgoing
                    ? $"This item {RelationPhrases.Phrase(edge.RelationTypeCode)} "
                    : RelationPhrases.Inverse(edge.RelationTypeCode) is { } inverse
                        ? $"This item {inverse} "
                        : $"This item is the target of \"{RelationPhrases.Phrase(edge.RelationTypeCode)}\" from ";
                if (RelationDetails.Describe(edge.RelationTypeCode, edge.Details) is { } details)
                    lead = $"({Clip(details, 300)}) {lead}";
                if (!string.IsNullOrWhiteSpace(edge.Rationale))
                    lead = $"(because: {Clip(edge.Rationale, 300)}) {lead}";
                if (!await AddItemAsync(lead, other))
                    break;
            }
            text.Add("\n");
        }

        var links = (await plans.ListLinksAsync(tenant, project, ct)).Where(l => l.KnowledgeItemId == item.Id).ToArray();
        text.Add("## Work built from it\n");
        if (links.Length == 0)
            text.Add("No work is linked to it yet.\n");
        foreach (var link in links.Take(MaxListed))
        {
            if (await work.GetWorkItemAsync(tenant, project, link.WorkItemId, ct) is not { } workItem)
                continue;
            var older = item.CurrentRevisionId is { } current && link.RevisionId != current ? " (built on an older revision of this item)" : "";
            if (!text.Add($"{workItem.Key}: {workItem.Title} (planned {workItem.PlannedState}, reported {workItem.ReportedState}){older}\n" +
                (string.IsNullOrWhiteSpace(workItem.Description) ? "" : $"  {Clip(workItem.Description, 500)}\n")))
                break;
        }
        text.Add("\n");

        if (Keywords(question) is { } query)
        {
            var hits = (await search.SearchAsync(tenant, project, ceiling, new SearchKnowledgeRequest(query, Limit: 20), ct)).Items
                .Select(hit => Visible(new KnowledgeItemId(hit.ItemId)))
                .OfType<KnowledgeItem>()
                .Where(other => !included.Contains(other.Id))
                .DistinctBy(other => other.Id)
                .Take(MaxSearchHits)
                .ToArray();
            if (hits.Length > 0)
            {
                text.Add($"## Other items that mention: {query.Replace(" or ", ", ")}\n");
                foreach (var hit in hits)
                {
                    if (!await AddItemAsync("", hit))
                        break;
                }
                text.Add("\n");
            }
        }

        if (hidden.Count > 0)
            text.Force($"{hidden.Count} connected item(s) are above the classification limit for the assistant and were left out.\n");
        if (text.Truncated)
            text.Force("Some context was left out to keep this short.\n");
        return text.ToString();
    }

    /// <summary>The question's distinctive words, joined so a search finds items that use any of them.</summary>
    public static string? Keywords(string question)
    {
        var words = WordPattern().Matches(question.ToLowerInvariant())
            .Select(m => m.Value.Length > 30 ? m.Value[..30] : m.Value)
            .Where(w => !CommonWords.Contains(w))
            .Distinct()
            .Take(8)
            .ToArray();
        return words.Length == 0 ? null : string.Join(" or ", words);
    }

    private static string Clip(string value, int max)
    {
        var flat = value.Trim();
        return flat.Length <= max ? flat : flat[..(max - 1)].TrimEnd() + "…";
    }

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}_-]{3,}")]
    private static partial Regex WordPattern();

    private sealed class Budget(int max)
    {
        private readonly StringBuilder _text = new();
        public bool Truncated { get; private set; }

        /// <summary>Adds the text if it fits; otherwise remembers that something was left out.</summary>
        public bool Add(string value)
        {
            if (_text.Length + value.Length > max)
            {
                Truncated = true;
                return false;
            }
            _text.Append(value);
            return true;
        }

        public void Force(string value) => _text.Append(value);

        public override string ToString() => _text.ToString();
    }
}
