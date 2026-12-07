using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Application.SourceControl;
using DevWeave.Application.Specifications;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Planning;

/// <summary>
/// One item of a bundle. <see cref="Content"/> is null for a mention, for an item nobody has written yet, and when it may not
/// be given to agents (<see cref="NotAllowed"/>); <see cref="Clipped"/> says it was too long to give in full. An item is
/// approved when a person reviewed exactly the revision given here. <see cref="Answers"/> are what reviewers asked about an
/// item to build and were told.
/// </summary>
public sealed record BundleEntry(
    KnowledgeItem Item,
    BundleSection Section,
    bool Mention,
    IReadOnlyList<BundleConnection> Connections,
    int? RevisionNumber,
    bool Approved,
    string? Content,
    bool Clipped,
    bool NotAllowed,
    IReadOnlyList<KnowledgeQuestion> Answers);

/// <summary>
/// Everything recorded about what a piece of work has to build, in one answer. <see cref="LeftOut"/> names what did not
/// fit; <see cref="Withheld"/> counts what the reader asked about may not see, and is only ever more than zero for a person
/// looking at what an agent receives. <see cref="History"/> is what happened to the work before, as the reader would say it.
/// <see cref="PullRequests"/> is what GitHub says about it, and <see cref="PullRequestRule"/> how a new one is found.
/// </summary>
public sealed record ImplementationBundle(
    WorkItem? Work,
    IReadOnlyList<BundleEntry> Entries,
    IReadOnlyList<KnowledgeItem> LeftOut,
    IReadOnlyList<string> Technology,
    IReadOnlyList<string> Warnings,
    int Withheld,
    IReadOnlyList<BundleEvent> History)
{
    public IReadOnlyList<PullRequestView> PullRequests { get; init; } = [];
    public string? PullRequestRule { get; init; }
}

/// <summary>Something that happened to the work: who did it ("You", "A person" or "Another agent"), what, and what they wrote.</summary>
public sealed record BundleEvent(string Who, string What, string? Reason, DateTimeOffset At);

/// <summary>
/// Puts together what an agent needs to build a work item without asking: the design item the work is linked to, at the
/// revision a person approved for it, and what the relations say about building it (<see cref="BundleSelection"/>). It
/// reads only what the caller may read, stays within a size limit, and says what is not settled.
/// </summary>
public sealed class ImplementationBundles(
    PlanDesignService planning,
    IPlanDesignRepository plans,
    IKnowledgeRevisionRepository revisions,
    IRelationshipRepository relationships,
    IWorkPlanningRepository work,
    IKnowledgeQuestionRepository questions,
    IPrincipalRepository principals,
    PullRequestReader pullRequests,
    WorkNews news,
    SpecificationService specifications,
    IContentInspector inspector)
{
    /// <summary>The content one bundle may carry: about ten thousand tokens, so it helps the agent instead of filling its memory.</summary>
    public const int MaxChars = 40_000;
    public const int MaxSubjectChars = 16_000;
    public const int MaxItemChars = 5_000;
    public const int MaxMentions = 60;
    private const int MaxAnswers = 10;
    private const int MaxHistory = 20;

    public async Task<ImplementationBundle> ForWorkAsync(TenantId tenant, ProjectId project, PrincipalId actor, WorkItemId workItemId,
        Classification? limit = null, CancellationToken ct = default)
    {
        var readable = await planning.ReadableAsync(tenant, project, actor, limit, ct);
        var item = await work.GetWorkItemAsync(tenant, project, workItemId, ct)
            ?? throw new NotFoundException("Work item was not found in this project.");
        var (history, earlier) = await HistoryAsync(tenant, project, actor, workItemId, ct);
        var onGitHub = await pullRequests.ReadAsync(tenant, project, ct);
        earlier = [.. earlier, .. await news.NoLongerFinishedAsync(tenant, project, item, ct), .. PullRequestAdvice.Warnings(item, onGitHub.For(item.Id))];
        ImplementationBundle WithGitHub(ImplementationBundle bundle) => bundle with
        {
            PullRequests = onGitHub.For(item.Id),
            PullRequestRule = onGitHub.Connected ? PullRequestAdvice.Rule(item) : null,
        };
        var links = (await plans.ListLinksAsync(tenant, project, ct)).Where(link => link.WorkItemId == workItemId).ToArray();
        var pinned = links.Where(link => readable.Items.ContainsKey(link.KnowledgeItemId))
            .GroupBy(link => link.KnowledgeItemId)
            .ToDictionary(group => group.Key, group => (KnowledgeRevisionId?)group.OrderByDescending(link => link.CreatedAt).First().RevisionId);

        // Work can say what it is about in words, and then nothing links it.
        var named = readable.Items.Values
            .Where(candidate => candidate.State != InfoState.Rejected && !pinned.ContainsKey(candidate.Id) && NamesKey($"{item.Title}\n{item.Description}", candidate.Key))
            .OrderBy(candidate => candidate.Key, StringComparer.Ordinal)
            .ToArray();
        if (pinned.Count > 0)
            return WithGitHub(await BuildAsync(tenant, project, actor, item, pinned, named, earlier, history, readable, ct));
        var subjects = named.ToDictionary(candidate => candidate.Id, candidate => candidate.CurrentRevisionId);
        return WithGitHub(await BuildAsync(tenant, project, actor, item, subjects, [], named.Length == 0 ? earlier :
            [.. earlier, $"This work is not linked to a design item you can read. {string.Join(", ", named.Select(candidate => candidate.Key))} is here because the work names it, " +
             "so this is the newest version, and nobody approved the work for it. Ask a person if it is not what you expect."], history, readable, ct));
    }

    public async Task<ImplementationBundle> ForItemAsync(TenantId tenant, ProjectId project, PrincipalId actor, KnowledgeItemId itemId,
        Classification? limit = null, CancellationToken ct = default)
    {
        var readable = await planning.ReadableAsync(tenant, project, actor, limit, ct);
        if (!readable.Items.TryGetValue(itemId, out var item))
            throw new NotFoundException("Knowledge item was not found in this project.");
        var subject = new Dictionary<KnowledgeItemId, KnowledgeRevisionId?> { [itemId] = item.CurrentRevisionId };
        return await BuildAsync(tenant, project, actor, null, subject, [], [], [], readable, ct);
    }

    private async Task<ImplementationBundle> BuildAsync(TenantId tenant, ProjectId project, PrincipalId actor, WorkItem? workItem,
        Dictionary<KnowledgeItemId, KnowledgeRevisionId?> subjects, IReadOnlyList<KnowledgeItem> named, IEnumerable<string> notes,
        IReadOnlyList<BundleEvent> history, ReadableProject readable, CancellationToken ct)
    {
        var edges = (await relationships.ListByProjectAsync(tenant, project, ct)).Where(edge => edge.Status == RelationshipStatus.Active).ToArray();
        var parents = (await plans.ListNodesAsync(tenant, project, ct)).ToDictionary(node => node.ItemId, node => node.ParentItemId);
        var selected = BundleSelection.Select(subjects.Keys.Select(id => readable.Items[id]).ToArray(), readable.Items, edges, parents, named).ToList();
        var warnings = new List<string>(notes);
        var entries = new List<BundleEntry>();
        var leftOut = new List<KnowledgeItem>();
        var used = 0;

        // The content that was read, for finding the words and things it names.
        var text = new StringBuilder(workItem is null ? "" : $"{workItem.Title}\n{workItem.Description}\n");

        async Task AddAsync(SelectedItem chosen)
        {
            var item = chosen.Item;
            var isSubject = chosen.Section == BundleSection.Build;
            var revisionId = isSubject ? subjects[item.Id] : item.CurrentRevisionId;
            var revision = revisionId is null ? null : await revisions.GetByIdAsync(tenant, revisionId, ct);
            // A revision the work is linked to was approved when it was linked; any other is approved if the item is.
            var approved = revision is not null && (revision.Id != item.CurrentRevisionId ? isSubject : item.ReviewState == ReviewState.Reviewed);
            var content = revision?.Content;
            var notAllowed = content is not null && !await IsAllowedAsync(item, content, ct);
            if (notAllowed)
                content = null;

            var max = isSubject ? MaxSubjectChars : MaxItemChars;
            var clipped = content?.Length > max;
            if (clipped)
                content = Clip(content!, max);
            if (!isSubject && content is not null && used + content.Length > MaxChars)
            {
                leftOut.Add(item);
                return;
            }
            used += content?.Length ?? 0;
            text.AppendLine(item.Title).AppendLine(content);
            entries.Add(new BundleEntry(item, chosen.Section, Mention: false, chosen.Connections, revision?.RevisionNumber, approved, content, clipped,
                notAllowed, isSubject ? await AnswersAsync(tenant, project, item, warnings, ct) : []));

            if (isSubject && revision is not null && revision.Id != item.CurrentRevisionId)
                warnings.Add($"{item.Key} was changed after this work was linked to it. This is revision {revision.RevisionNumber}, which the work was approved for; " +
                             $"the newest is {item.CurrentRevisionNumber}. Build this one, or ask a person to link the work to the newer one.");
        }

        foreach (var chosen in selected.Where(entry => !entry.Mention && entry.Section < BundleSection.Terms))
            await AddAsync(chosen);

        // An interface does not have a relation to the things it exchanges, and nothing has one to every word it uses.
        foreach (var found in await NamedAsync(tenant, selected, entries, readable, text.ToString(), ct))
            await AddAsync(found);
        foreach (var chosen in selected.Where(entry => !entry.Mention && entry.Section >= BundleSection.Terms))
            await AddAsync(chosen);

        // Something named by a relation and then found in the texts is already there in full.
        var mentions = selected.Where(entry => entry.Mention && entries.All(given => given.Item.Id != entry.Item.Id)).ToArray();
        entries.AddRange(mentions.Take(MaxMentions).Select(entry => new BundleEntry(entry.Item, entry.Section, Mention: true, entry.Connections,
            entry.Item.CurrentRevisionId is null ? null : entry.Item.CurrentRevisionNumber, entry.Item.ReviewState == ReviewState.Reviewed, null, Clipped: false,
            NotAllowed: false, [])));
        if (mentions.Length > MaxMentions)
            warnings.Add($"{mentions.Length - MaxMentions} more connected items are not listed.");

        Warn(warnings, subjects.Count, selected, entries, edges, readable);
        var withheld = edges
            .SelectMany(edge => new[] { (edge.SourceItemId, edge.TargetItemId), (edge.TargetItemId, edge.SourceItemId) })
            .Where(ends => readable.Withheld.Contains(ends.Item2) && selected.Any(entry => entry.Item.Id == ends.Item1 && !entry.Mention))
            .Select(ends => ends.Item2)
            .Distinct()
            .Count();
        return new ImplementationBundle(
            workItem,
            entries.OrderBy(entry => entry.Section).ThenBy(entry => entry.Mention).ToArray(),
            leftOut,
            await TechnologyAsync(tenant, project, actor, ct),
            warnings,
            withheld,
            history);
    }

    /// <summary>
    /// What happened to the work before, and what that means for whoever has it now. Work that was sent back or left
    /// unfinished is not new: something probably exists, and somebody said what was wrong with it.
    /// </summary>
    private async Task<(IReadOnlyList<BundleEvent> Told, IReadOnlyList<string> Warnings)> HistoryAsync(TenantId tenant, ProjectId project,
        PrincipalId reader, WorkItemId workItemId, CancellationToken ct)
    {
        var events = WorkHistory.Tell(await work.ListTransitionsAsync(tenant, project, workItemId, ct));
        var people = new HashSet<PrincipalId>();
        foreach (var actor in events.Select(entry => entry.Actor).Distinct())
        {
            if ((await principals.GetByIdAsync(tenant, actor, ct))?.Type == PrincipalType.Human)
                people.Add(actor);
        }
        string Who(PrincipalId actor) => actor == reader ? "You" : people.Contains(actor) ? "A person" : "Another agent";

        var warnings = new List<string>();
        var sinceFinished = events.Reverse().TakeWhile(entry => entry.Kind != WorkEventKind.Finished).Reverse().ToArray();
        if (sinceFinished.LastOrDefault(entry => entry.Kind == WorkEventKind.SentBack) is { } sentBack)
            warnings.Add($"This work was done before, and {(sentBack.Actor == reader ? "you" : "a person")} sent it back: \"{sentBack.Reason}\" " +
                         "Put that right. Do not start over: look in the repository for what is there.");
        else if (sinceFinished.LastOrDefault(entry => entry.Actor != reader &&
                     entry.Kind is WorkEventKind.GivenBack or WorkEventKind.TakenAway or WorkEventKind.Stuck or WorkEventKind.Failed or WorkEventKind.Started or WorkEventKind.Progress) is { } left)
            warnings.Add($"Somebody worked on this before and did not finish it. The last thing written: \"{left.Reason ?? "nothing"}\" " +
                         "Read history, and look in the repository for what is there.");
        if (sinceFinished.LastOrDefault(entry => entry.Kind is WorkEventKind.OfferedAgain or WorkEventKind.GivenBack) is { Kind: WorkEventKind.OfferedAgain } again)
            warnings.Insert(0, $"Agents gave this work back several times, and a person wants you to try again: \"{again.Reason}\"");
        return (events.TakeLast(MaxHistory).Select(entry => new BundleEvent(Who(entry.Actor), entry.What, entry.Reason, entry.At)).ToArray(), warnings);
    }

    /// <summary>
    /// The words with a fixed meaning that the bundle's texts use, and the entities an interface to build names in its
    /// operations, when no relation already brought them in.
    /// </summary>
    private async Task<IReadOnlyList<SelectedItem>> NamedAsync(TenantId tenant, List<SelectedItem> selected, List<BundleEntry> entries,
        ReadableProject readable, string text, CancellationToken ct)
    {
        var known = selected.Where(entry => !entry.Mention).Select(entry => entry.Item.Id).ToHashSet();
        var candidates = readable.Items.Values
            .Where(item => !known.Contains(item.Id) && item.State != InfoState.Rejected && item.CurrentRevisionId is not null)
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .ToArray();
        var found = new List<SelectedItem>();

        foreach (var contract in entries.Where(entry => entry is { Section: BundleSection.Build, Item.TypeId: "architecture.interface", Content: not null }))
        {
            found.AddRange(candidates
                .Where(item => item.TypeId == "domain.entity" && found.All(other => other.Item.Id != item.Id) && Names(contract.Content!, item.Title))
                .Select(item => new SelectedItem(item, BundleSection.Data, Mention: false, [new($"{contract.Item.Title} names {item.Title}", null, null)])));
        }
        foreach (var term in candidates.Where(item => BundleSelection.Kind(item.TypeId) == BundleSection.Terms))
        {
            var content = (await revisions.GetByIdAsync(tenant, term.CurrentRevisionId!, ct))?.Content;
            if (Names(text, term.Title) || WordsFor(content).Any(word => Names(text, word)))
                found.Add(new SelectedItem(term, BundleSection.Terms, Mention: false, []));
        }
        return found;
    }

    /// <summary>A term's word and the other words people use for it.</summary>
    private static IEnumerable<string> WordsFor(string? content)
    {
        if (Parse(content) is not { } values)
            yield break;
        if (values["term"] is JsonValue term && term.TryGetValue<string>(out var word))
            yield return word;
        foreach (var synonym in values["synonyms"] as JsonArray ?? [])
        {
            if (synonym is JsonValue value && value.TryGetValue<string>(out var other))
                yield return other;
        }
    }

    /// <summary>Whether the text uses the word as a word, alone or in the plural.</summary>
    private static bool Names(string text, string word) =>
        word.Trim().Length > 2 &&
        Regex.IsMatch(text, $@"(?<!\w){Regex.Escape(word.Trim())}(s|es)?(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Whether the text names an item by its key: REQ-1, but not the REQ-1 in REQ-12 or NFREQ-1. A key that is only letters,
    /// such as AUTH, is an ordinary word too, so it does not count.
    /// </summary>
    private static bool NamesKey(string text, string key) =>
        key.Any(letter => !char.IsLetter(letter)) &&
        Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(key)}(?![\w-])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The start of a text, without half a character at the end.</summary>
    internal static string Clip(string text, int max) => text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)] + "…";

    /// <summary>What reviewers asked about an item and were told. A question nobody answered is worth knowing before building.</summary>
    private async Task<IReadOnlyList<KnowledgeQuestion>> AnswersAsync(TenantId tenant, ProjectId project, KnowledgeItem item, List<string> warnings, CancellationToken ct)
    {
        var asked = await questions.ListForItemAsync(tenant, project, item.Id, ct);
        var open = asked.Where(question => question.Status == KnowledgeQuestionStatus.Open).ToArray();
        if (open.Length > 0)
            warnings.Add($"A reviewer asked about {item.Key} and has no answer yet: {string.Join(" / ", open.Take(3).Select(question => $"\"{Clip(question.Text, 300)}\""))}");
        return asked.Where(question => question.Status == KnowledgeQuestionStatus.Answered && question.Answer is not null)
            .OrderByDescending(question => question.AnsweredAt)
            .Take(MaxAnswers)
            .Reverse()
            .ToArray();
    }

    private static void Warn(List<string> warnings, int subjects, List<SelectedItem> selected, List<BundleEntry> entries,
        IReadOnlyList<Relationship> edges, ReadableProject readable)
    {
        if (subjects == 0)
        {
            warnings.Add("No design item you can read is linked to this work. Its title and description are all there is: ask a person if they are not enough.");
            return;
        }

        // Also for an item that did not fit: what it says about the others is true all the same.
        var involved = selected.Where(entry => !entry.Mention).Select(entry => entry.Item.Id).ToHashSet();
        foreach (var edge in edges)
        {
            if (!readable.Items.TryGetValue(edge.SourceItemId, out var source) || !readable.Items.TryGetValue(edge.TargetItemId, out var target) ||
                source.State == InfoState.Rejected || target.State == InfoState.Rejected)
                continue;
            if (edge.RelationTypeCode == RelationTypeCodes.Supersedes && involved.Contains(target.Id))
                warnings.Add($"{target.Key} has been replaced by {source.Key}. Ask a person before you build on {target.Key}.");
            if (edge.RelationTypeCode == RelationTypeCodes.ConflictsWith && involved.Contains(source.Id) && involved.Contains(target.Id))
                warnings.Add($"{source.Key} and {target.Key} cannot both hold, and nobody has decided between them. Ask a person first.");
        }

        var given = entries.Where(entry => !entry.Mention).ToDictionary(entry => entry.Item.Id);
        var resolved = edges.Where(edge => edge.RelationTypeCode == RelationTypeCodes.Resolves).Select(edge => edge.TargetItemId).ToHashSet();
        foreach (var question in given.Values.Where(entry => entry.Item.TypeId == "governance.open-question" && !resolved.Contains(entry.Item.Id)))
        {
            var content = Parse(question.Content);
            if (content?["status"]?.ToString() is "answered" or "deferred")
                continue;
            warnings.Add(content?["blocking"] is JsonValue blocking && blocking.TryGetValue<bool>(out var stops) && stops
                ? $"{question.Item.Key} (\"{question.Item.Title}\") is not answered yet, and work has to wait for it. Do not guess: release the work and ask a person."
                : $"{question.Item.Key} (\"{question.Item.Title}\") is not answered yet. Do not guess: ask a person if your work depends on it.");
        }

        var unapproved = given.Values.Where(entry => !entry.Approved).Select(entry => entry.Item.Key).ToArray();
        if (unapproved.Length > 0)
            warnings.Add($"Not approved yet, so it may still change: {string.Join(", ", unapproved.Take(12))}" +
                         (unapproved.Length > 12 ? $" and {unapproved.Length - 12} more." : "."));
    }

    /// <summary>Source code and secrets are kept out of what agents are given, also when an item labelled otherwise carries them.</summary>
    private async Task<bool> IsAllowedAsync(KnowledgeItem item, string content, CancellationToken ct) =>
        item.RepresentationKind != RepresentationKind.SourceCode &&
        (await inspector.InspectAsync("", "application/json", Encoding.UTF8.GetBytes(content), ct)).Verdict == ContentVerdict.Allow;

    /// <summary>The technology choices that bind the project, such as "language.backend: csharp".</summary>
    private async Task<IReadOnlyList<string>> TechnologyAsync(TenantId tenant, ProjectId project, PrincipalId actor, CancellationToken ct) =>
        (await specifications.EffectiveAsync(tenant, project, actor, ct)).Resolutions
            .Where(resolution => resolution.Binding is not null)
            .Select(resolution => (resolution.Topic, resolution.Binding!.Decision))
            .Select(entry => $"{entry.Topic}: {entry.Decision.Choice}" +
                             (entry.Decision.Params.Count == 0 ? "" : $" ({string.Join(", ", entry.Decision.Params.Select(p => $"{p.Key} {p.Value}"))})"))
            .ToArray();

    internal static JsonObject? Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;
        try
        {
            return JsonNode.Parse(content) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
