using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Relations;
using static DevWeave.Domain.Relations.RelationTypeCodes;

namespace DevWeave.Application.Planning;

/// <summary>What a part of the bundle is for, in the order an agent needs it. The order also decides what is kept when it gets too long.</summary>
public enum BundleSection
{
    Build,
    OpenPoints,
    Checks,
    Requirements,
    Parts,
    Rules,
    Contracts,
    Data,
    Behaviour,
    Access,
    Operation,
    Terms,
    Purpose,
    Related,
}

/// <summary>One relation that brought an item into the bundle, as a sentence, with what it adds to its two ends.</summary>
public sealed record BundleConnection(string Reads, string? Details, string? Rationale);

/// <summary>An item the bundle holds. A mention is named with how it is connected; the others come with their content.</summary>
public sealed record SelectedItem(KnowledgeItem Item, BundleSection Section, bool Mention, IReadOnlyList<BundleConnection> Connections);

/// <summary>
/// Picks what an agent needs to build an item: starting from the item, it follows the relations that say something about
/// building it, and stops where the design turns to other work. From a requirement that is the parts that satisfy it, what
/// those parts use, store and must follow, who may use them and how it is all tested; but not the other requirements the
/// same parts satisfy. The plan's outline counts too, because many designs say most of what they say by what sits where: the
/// part an item is in, what it is broken down into, and the rules recorded beside it.
/// </summary>
public static class BundleSelection
{
    /// <summary>Why an item is in the bundle, which decides what is followed from it.</summary>
    private enum Role
    {
        /// <summary>Named only.</summary>
        Mention,
        /// <summary>Given in full, and nothing is followed from it.</summary>
        Detail,
        /// <summary>The item to build.</summary>
        Subject,
        /// <summary>A part that carries the item out, so building the item means working on it.</summary>
        Carrier,
        /// <summary>A part that offers an interface the bundle holds.</summary>
        Provider,
        /// <summary>Another component or system that is called.</summary>
        Dependency,
        Requirement,
        Contract,
        Data,
        Behaviour,
    }

    private sealed class Node(KnowledgeItem item, Role role, BundleSection section)
    {
        public KnowledgeItem Item { get; } = item;
        public Role Role { get; set; } = role;
        public BundleSection Section { get; set; } = section;
        public Dictionary<object, BundleConnection> Connections { get; } = [];
    }

    /// <param name="subjects">The items to build, in the order the work names them.</param>
    /// <param name="items">Every item the reader may see. A relation to any other item is not followed.</param>
    /// <param name="edges">The project's relationships.</param>
    /// <param name="parents">Where each item of the outline sits: its parent, or null for the root.</param>
    /// <param name="named">Items the work itself names, with no relation to say so.</param>
    public static IReadOnlyList<SelectedItem> Select(
        IReadOnlyList<KnowledgeItem> subjects,
        IReadOnlyDictionary<KnowledgeItemId, KnowledgeItem> items,
        IEnumerable<Relationship> edges,
        IReadOnlyDictionary<KnowledgeItemId, KnowledgeItemId?>? parents = null,
        IEnumerable<KnowledgeItem>? named = null)
    {
        var active = edges.Where(edge => edge.Status == RelationshipStatus.Active).ToArray();
        var byItem = active.SelectMany(edge => new[] { (Id: edge.SourceItemId, Edge: edge), (Id: edge.TargetItemId, Edge: edge) })
            .Distinct()
            .ToLookup(entry => entry.Id, entry => entry.Edge);
        var nodes = new Dictionary<KnowledgeItemId, Node>();
        var order = new List<Node>();
        var queue = new Queue<Node>();
        foreach (var subject in subjects.DistinctBy(item => item.Id))
        {
            var node = new Node(subject, Role.Subject, BundleSection.Build);
            nodes.Add(subject.Id, node);
            order.Add(node);
            queue.Enqueue(node);
        }

        void Reach(KnowledgeItem item, Role role, BundleSection section, object because, BundleConnection connection)
        {
            // A person decided against a rejected item, so it is no part of what to build.
            if (item.State == InfoState.Rejected)
                return;
            if (!nodes.TryGetValue(item.Id, out var node))
            {
                node = new Node(item, role, section);
                nodes.Add(item.Id, node);
                order.Add(node);
                queue.Enqueue(node);
            }
            else if (Strength(role) > Strength(node.Role))
            {
                // Named earlier, and now needed for more than its name.
                node.Role = role;
                node.Section = section;
                queue.Enqueue(node);
            }
            node.Connections.TryAdd(because, connection);
        }

        void Walk()
        {
            // Nearest first, so an item reached in two ways is placed by the closer one.
            while (queue.TryDequeue(out var at))
            {
                foreach (var edge in byItem[at.Item.Id])
                {
                    var outgoing = edge.SourceItemId == at.Item.Id;
                    var otherId = outgoing ? edge.TargetItemId : edge.SourceItemId;
                    if (otherId == at.Item.Id || !items.TryGetValue(otherId, out var other))
                        continue;
                    if (Follow(at.Role, at.Item.TypeId, edge.RelationTypeCode, outgoing, other.TypeId) is { } role)
                        Reach(other, role, SectionOf(edge.RelationTypeCode, outgoing, other.TypeId), edge.Id, Connection(edge, items));
                }
            }
        }

        // What a relation says comes first: a rule in the same part of the plan that conflicts with the item is not a rule to follow.
        Walk();
        foreach (var item in named ?? [])
            Reach(item, ByKind(item.TypeId), Kind(item.TypeId), item.Id, new BundleConnection($"The work names {item.Key}", null, null));
        foreach (var subject in subjects)
        {
            foreach (var (item, role, reads) in Around(subject, items, parents ?? new Dictionary<KnowledgeItemId, KnowledgeItemId?>()))
                Reach(item, role, Kind(item.TypeId), reads, new BundleConnection(reads, null, null));
        }
        Walk();

        return order
            .Select(node => new SelectedItem(node.Item, node.Section, node.Role == Role.Mention, node.Connections.Values.ToArray()))
            .OrderBy(selected => selected.Section)
            .ToArray();
    }

    public static BundleConnection Connection(Relationship edge, IReadOnlyDictionary<KnowledgeItemId, KnowledgeItem> items) => new(
        $"{items[edge.SourceItemId].Title} {RelationPhrases.Phrase(edge.RelationTypeCode)} {items[edge.TargetItemId].Title}",
        RelationDetails.Describe(edge.RelationTypeCode, edge.Details),
        edge.Rationale);

    /// <summary>
    /// What the outline says about an item to build: the part it is in, what is above that, what it is broken down into, and
    /// the rules recorded in the same part. Beside an item directly under the root sits the rest of the plan, so there the
    /// neighbours say nothing.
    /// </summary>
    private static IEnumerable<(KnowledgeItem Item, Role Role, string Reads)> Around(KnowledgeItem subject,
        IReadOnlyDictionary<KnowledgeItemId, KnowledgeItem> items, IReadOnlyDictionary<KnowledgeItemId, KnowledgeItemId?> parents)
    {
        KnowledgeItem? Above(KnowledgeItem item) =>
            parents.GetValueOrDefault(item.Id) is { } id ? items.GetValueOrDefault(id) : null;
        IEnumerable<KnowledgeItem> Under(KnowledgeItem item) =>
            parents.Where(entry => entry.Value == item.Id).Select(entry => items.GetValueOrDefault(entry.Key)).OfType<KnowledgeItem>();
        static string PartOf(KnowledgeItem child, KnowledgeItem parent) => $"In the plan, {child.Title} is part of {parent.Title}";

        foreach (var child in Under(subject))
        {
            yield return (child, Kind(child.TypeId) switch
            {
                BundleSection.Purpose => Role.Mention,
                BundleSection.Parts => Role.Detail,
                _ => ByKind(child.TypeId),
            }, PartOf(child, subject));
            foreach (var deeper in Under(child))
                yield return (deeper, Role.Mention, PartOf(deeper, child));
        }

        if (Above(subject) is not { } parent)
            yield break;
        // A requirement kept under a module is built in that module, also when no relation says so.
        var isPlace = Kind(parent.TypeId) == BundleSection.Parts && Kind(subject.TypeId) != BundleSection.Parts;
        yield return (parent, isPlace ? Role.Carrier : Kind(parent.TypeId) == BundleSection.Purpose ? Role.Mention : Role.Detail, PartOf(subject, parent));

        if (parents.GetValueOrDefault(parent.Id) is not null)
        {
            foreach (var rule in Under(parent).Where(item => item.Id != subject.Id && Kind(item.TypeId) == BundleSection.Rules))
                yield return (rule, Role.Detail, $"{rule.Title} is recorded in the same part of the plan, {parent.Title}");
        }
        for (var (below, above) = (parent, Above(parent)); above is not null; (below, above) = (above, Above(above)))
            yield return (above, Role.Mention, PartOf(below, above));
    }

    private static int Strength(Role role) => role switch
    {
        Role.Mention => 0,
        Role.Detail => 1,
        _ => 2,
    };

    /// <summary>What the other end of a relation is to the bundle, or null when the relation leads to other work.</summary>
    private static Role? Follow(Role at, string typeId, string code, bool outgoing, string other) => at switch
    {
        Role.Subject => FromSubject(code, outgoing, other),
        Role.Carrier => FromCarrier(code, outgoing, other),
        Role.Provider => (code, outgoing) switch
        {
            (Governs, false) or (RunsOn, true) => Role.Detail,
            _ => null,
        },
        Role.Dependency => (code, outgoing) is (Exposes, true) ? Role.Contract : null,
        Role.Requirement => (code, outgoing) switch
        {
            (Verifies, false) or (ConflictsWith, _) => Role.Detail,
            _ => null,
        },
        Role.Contract => (code, outgoing) switch
        {
            (Grants, false) or (Governs, false) or (Supersedes, false) => Role.Detail,
            (Exposes, false) => Role.Mention,
            _ => null,
        },
        Role.Data => (code, outgoing) switch
        {
            (Stores, false) or (Governs, false) or (Protects, false) or (Grants, false) => Role.Detail,
            (Contains, true) => Role.Detail,
            (DependsOn, false) when IsStateMachine(other) => Role.Behaviour,
            _ => null,
        },
        Role.Behaviour => (code, outgoing) is (Governs, false) or (Grants, false) ? Role.Detail : null,
        Role.Detail => typeId == OpenQuestion && (code, outgoing) is (Resolves, false) ? Role.Detail : null,
        _ => null,
    };

    private static Role? FromSubject(string code, bool outgoing, string other) => (code, outgoing) switch
    {
        (Satisfies, false) => Kind(other) == BundleSection.Rules ? Role.Detail : Role.Carrier,
        (Implements, false) or (Governs, true) or (Protects, true) => Role.Carrier,
        (Exposes, false) => Role.Provider,
        (Exposes, true) => Role.Contract,
        (Reads, true) or (Writes, true) or (Stores, true) => Role.Data,
        (Triggers, true) or (Emits, true) or (ReactsTo, true) or (ParticipatesIn, true) => Role.Behaviour,
        (DependsOn, false) when IsStateMachine(other) => Role.Behaviour,
        (Satisfies, true) or (Implements, true) or (Uses, true) or (DependsOn, true) or (Verifies, true) or (Refines, _) => ByKind(other),
        // A component's own parts are named in full, but their insides are their own work.
        (Contains, true) => Kind(other) == BundleSection.Parts ? Role.Detail : ByKind(other),
        (Contains, false) => Kind(other) == BundleSection.Parts ? Role.Carrier : Role.Mention,
        (ParticipatesIn, false) => Participant(other),
        (Verifies, false) or (Governs, false) or (Protects, false) or (Grants, false) or (Stores, false) or (RunsOn, true) or
            (AssociatesWith, _) or (BasedOn, true) or (Threatens, false) or (ConflictsWith, _) or (Supersedes, false) or
            (Resolves, false) => Role.Detail,
        (References, true) => other == Term ? Role.Detail : Role.Mention,
        // Recorded on every revision already, or said by items that merely point here.
        (GeneratedBy, _) or (ApprovedBy, _) or (References, false) or (DerivedFrom, false) => null,
        // Somebody registered this relation because the platform's did not say it, so what it connects matters here.
        _ => RelationCatalogue.Find(code) is null ? Role.Detail : Role.Mention,
    };

    private static Role? FromCarrier(string code, bool outgoing, string other) => (code, outgoing) switch
    {
        (Exposes, true) => Role.Contract,
        (Exposes, false) or (Implements, false) => Role.Provider,
        (Reads, true) or (Writes, true) or (Stores, true) => Role.Data,
        (Triggers, true) or (Emits, true) or (ReactsTo, true) or (ParticipatesIn, true) => Role.Behaviour,
        (DependsOn, false) when IsStateMachine(other) => Role.Behaviour,
        (ParticipatesIn, false) => Participant(other),
        // What a part must satisfy as a rule holds for any change to it; the other requirements it satisfies are other work.
        (Satisfies, true) => Kind(other) == BundleSection.Rules ? Role.Detail : null,
        (Implements, true) or (Uses, true) or (DependsOn, true) => Kind(other) == BundleSection.Requirements ? null : ByKind(other),
        (RunsOn, true) or (BasedOn, true) or (Governs, false) or (Protects, false) or (Grants, false) or (Verifies, false) or
            (Stores, false) or (ConflictsWith, _) or (Supersedes, false) => Role.Detail,
        _ => null,
    };

    /// <summary>A component that takes part in a flow is where the flow is built. Who else takes part is said by the flow.</summary>
    private static Role Participant(string typeId) => Kind(typeId) switch
    {
        BundleSection.Parts => Role.Carrier,
        BundleSection.Contracts => Role.Dependency,
        BundleSection.Access => Role.Detail,
        _ => Role.Mention,
    };

    private static Role ByKind(string typeId) => Kind(typeId) switch
    {
        BundleSection.Requirements => Role.Requirement,
        BundleSection.Parts => Role.Dependency,
        BundleSection.Contracts => typeId == ExternalSystem ? Role.Dependency : Role.Contract,
        BundleSection.Data => Role.Data,
        BundleSection.Behaviour => Role.Behaviour,
        _ => Role.Detail,
    };

    private static BundleSection SectionOf(string code, bool outgoing, string other) => (code, outgoing) switch
    {
        (Verifies, false) => BundleSection.Checks,
        (ConflictsWith, _) or (Threatens, false) or (BasedOn, true) => BundleSection.OpenPoints,
        (Governs, false) or (Protects, false) => BundleSection.Rules,
        (Grants, false) or (Holds, _) => BundleSection.Access,
        (RunsOn, true) => BundleSection.Operation,
        (ContributesTo, true) or (Serves, true) => BundleSection.Purpose,
        _ => Kind(other),
    };

    private const string OpenQuestion = "governance.open-question";
    private const string Term = "domain.term";
    private const string ExternalSystem = "architecture.external-system";

    private static bool IsStateMachine(string typeId) => typeId == "behaviour.state-machine";

    /// <summary>Where an item of this type belongs when the relation itself does not say. Earlier plan.* and design.* names count as the type they became.</summary>
    public static BundleSection Kind(string typeId) => typeId switch
    {
        "requirements.functional" or "plan.requirement" or "plan.acceptance" or "plan.criterion" => BundleSection.Requirements,
        "architecture.component" or "design.component" or "plan.component" or "plan.module" or "plan.design" or "plan.architecture" or
            "experience.screen" => BundleSection.Parts,
        "architecture.interface" or ExternalSystem => BundleSection.Contracts,
        "domain.entity" or "architecture.data-store" => BundleSection.Data,
        "behaviour.flow" or "behaviour.state-machine" or "domain.event" => BundleSection.Behaviour,
        "requirements.nonfunctional" or "requirements.constraint" or "plan.constraint" or "domain.business-rule" or
            "architecture.decision" or "design.decision" or "plan.decision" or "specification.technical" or "plan.specification" => BundleSection.Rules,
        "verification.test-case" or "plan.test" or "plan.test-case" or "plan.verification" => BundleSection.Checks,
        "security.role" => BundleSection.Access,
        "architecture.node" or "delivery.environment" => BundleSection.Operation,
        OpenQuestion or "governance.risk" or "strategy.assumption" => BundleSection.OpenPoints,
        Term => BundleSection.Terms,
        "strategy.vision" or "strategy.goal" or "plan.goal" or "strategy.persona" => BundleSection.Purpose,
        _ => BundleSection.Related,
    };
}
