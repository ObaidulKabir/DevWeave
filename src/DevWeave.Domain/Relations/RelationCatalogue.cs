using DevWeave.Domain.Schema.Templates;
using static DevWeave.Domain.Relations.RelationDirection;
using static DevWeave.Domain.Relations.RelationTypeCodes;

namespace DevWeave.Domain.Relations;

/// <summary>
/// One relation as the platform defines it: how it reads from each end, what it means, and which Knowledge types it may
/// connect. An empty list of types means any type. <see cref="Offered"/> is false for a relation that stays readable and
/// registered but is no longer suggested for new designs.
/// </summary>
public sealed record RelationDefinition(
    int Ordinal,
    string Code,
    string Name,
    string Group,
    string Phrase,
    string Inverse,
    string Meaning,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Targets,
    bool WithinFamily = false,
    RelationDirection Direction = Forward,
    bool Offered = true)
{
    /// <summary>What a relationship of this kind can say beyond its two ends; empty when there is nothing more to say.</summary>
    public IReadOnlyList<TemplateField> Details => RelationDetails.FieldsOf(Code);
}

/// <summary>
/// The platform's relations. The database seeds them, agents and Studio read their wording and meaning, and the templates
/// name them, all from this list. SRS REL-003 mandates eleven; the others let a design say why something exists, what it
/// does with data, what it is built from, who may use it and how it is checked.
/// </summary>
public static class RelationCatalogue
{
    private const string Why = "Why it exists";
    private const string Structure = "Structure";
    private const string Behaviour = "Behaviour";
    private const string Data = "Data";
    private const string Realisation = "How it is built and run";
    private const string Governance = "Governance and access";
    private const string Risk = "Risk and open points";
    private const string Verification = "Verification and lifecycle";
    private const string General = "General";

    // Each type with the plan.* and design.* names earlier projects still use for it.
    private static readonly string[] Any = [];
    private static readonly string[] Goal = ["strategy.goal", "plan.goal"];
    private static readonly string[] Functional = ["requirements.functional", "plan.requirement"];
    private static readonly string[] Quality = ["requirements.nonfunctional"];
    private static readonly string[] Constraint = ["requirements.constraint", "plan.constraint"];
    private static readonly string[] Requirement = [.. Functional, .. Quality, .. Constraint, "plan.acceptance", "plan.criterion"];
    private static readonly string[] Decision = ["architecture.decision", "design.decision", "plan.decision"];
    private static readonly string[] Component = ["architecture.component", "design.component", "plan.component", "plan.module"];
    private static readonly string[] Specification = ["specification.technical", "plan.specification"];
    private static readonly string[] EarlierTests = ["plan.test", "plan.test-case", "plan.verification"];
    private const string Vision = "strategy.vision";
    private const string Persona = "strategy.persona";
    private const string Assumption = "strategy.assumption";
    private const string OpenQuestion = "governance.open-question";
    private const string RiskType = "governance.risk";
    private const string Entity = "domain.entity";
    private const string BusinessRule = "domain.business-rule";
    private const string DomainEvent = "domain.event";
    private const string StateMachine = "behaviour.state-machine";
    private const string Flow = "behaviour.flow";
    private const string Screen = "experience.screen";
    private const string Interface = "architecture.interface";
    private const string ExternalSystem = "architecture.external-system";
    private const string DataStore = "architecture.data-store";
    private const string Node = "architecture.node";
    private const string Environment = "delivery.environment";
    private const string Role = "security.role";
    private const string TestCase = "verification.test-case";

    public static IReadOnlyList<RelationDefinition> All { get; } =
    [
        // ---- Why it exists ----
        new(12, ContributesTo, "Contributes To", Why, "contributes to", "is advanced by",
            "Moves a goal or the product vision forward.",
            [.. Goal, .. Requirement, Screen, Flow, .. Component, .. Decision], [.. Goal, Vision]),
        new(13, Serves, "Serves", Why, "serves", "is served by",
            "Exists for this kind of person.",
            [.. Goal, .. Requirement, Screen, Flow], [Persona]),
        new(6, DerivedFrom, "Derived From", Why, "is derived from", "is the source of",
            "Came out of the other item, but is a different thing.", Any, Any),
        new(14, Refines, "Refines", Why, "refines", "is refined by",
            "Says the same thing in more detail.", Any, Any, WithinFamily: true),
        new(15, BasedOn, "Based On", Why, "is based on", "underpins",
            "Relies on an assumption, and needs another look if the assumption turns out false.", Any, [Assumption]),

        // ---- Structure ----
        new(1, Contains, "Contains", Structure, "contains", "is part of",
            "The other item is a part of this one. Where an item sits in the plan is the outline, not this relation.",
            Any, Any, WithinFamily: true),
        new(16, AssociatesWith, "Associates With", Structure, "is associated with", "is associated with",
            "Two entities are linked.", [Entity], [Entity], Direction: Bidirectional),
        new(2, DependsOn, "Depends On", Structure, "depends on", "is needed by",
            "Cannot be done, or is not valid, without the other item.", Any, Any),

        // ---- Behaviour ----
        new(17, Triggers, "Triggers", Behaviour, "triggers", "is triggered by",
            "Starts a flow, or moves something to another state.",
            [DomainEvent, Persona, ExternalSystem, Screen, Flow], [Flow, StateMachine]),
        new(18, ParticipatesIn, "Participates In", Behaviour, "takes part in", "involves",
            "Does something in a flow.",
            [Persona, .. Component, ExternalSystem, Role], [Flow]),
        new(19, Emits, "Emits", Behaviour, "emits", "is emitted by",
            "Makes a domain event happen.",
            [.. Component, Flow, ExternalSystem], [DomainEvent]),
        new(20, ReactsTo, "Reacts To", Behaviour, "reacts to", "is handled by",
            "Does something when a domain event happens.",
            [.. Component, Flow, BusinessRule], [DomainEvent]),

        // ---- Data ----
        new(21, Reads, "Reads", Data, "reads", "is read by",
            "Uses this data without changing it.",
            [.. Component, Flow, Screen], [Entity, DataStore]),
        new(22, Writes, "Writes", Data, "writes", "is written by",
            "Creates, changes or deletes this data.",
            [.. Component, Flow, Screen], [Entity, DataStore]),
        new(23, Stores, "Stores", Data, "stores", "is stored in",
            "Physically holds this data.", [DataStore], [Entity]),
        new(24, FlowsTo, "Flows To", Data, "flows to", "receives data from",
            "Data moves from one to the other.",
            [DataStore, .. Component, ExternalSystem], [DataStore, .. Component, ExternalSystem]),

        // ---- How it is built and run ----
        new(3, Satisfies, "Satisfies", Realisation, "satisfies", "is satisfied by",
            "A part of the design meets a requirement or follows a business rule.",
            [.. Component, Interface, DataStore, .. Decision, .. Specification, Screen, Flow, StateMachine, "plan.design", "plan.architecture"],
            [.. Requirement, BusinessRule]),
        new(4, Implements, "Implements", Realisation, "implements", "is implemented by",
            "A component carries out a contract, a specification or a lifecycle. To say it meets a requirement, use satisfies.",
            [.. Component, "plan.implementation"],
            [Interface, .. Specification, StateMachine, "plan.requirement", "plan.constraint"]),
        new(25, Exposes, "Exposes", Realisation, "exposes", "is exposed by",
            "Offers this interface to others.",
            [.. Component, ExternalSystem], [Interface]),
        new(26, Uses, "Uses", Realisation, "uses", "is used by",
            "Calls it or talks to it while running.",
            Component, [.. Component, Interface, ExternalSystem, DataStore]),
        new(27, RunsOn, "Runs On", Realisation, "runs on", "hosts",
            "Is deployed there.",
            [.. Component, DataStore], [Node, Environment]),

        // ---- Governance and access ----
        new(28, Governs, "Governs", Governance, "governs", "is governed by",
            "Must be followed when the other item is built or changed.",
            [.. Decision, .. Constraint, .. Quality, .. Specification, BusinessRule],
            [.. Component, Interface, DataStore, Screen, Flow, Entity]),
        new(29, Grants, "Grants", Governance, "gives access to", "is accessible to",
            "People or systems with this role may use it.",
            [Role], [Screen, Interface, Entity, Flow, DataStore]),
        new(30, Holds, "Holds", Governance, "holds", "is held by",
            "This kind of person or system has the role.",
            [Persona, ExternalSystem], [Role]),
        new(31, Protects, "Protects", Governance, "protects", "is protected by",
            "Guards data or a part of the product.",
            [.. Decision, .. Component, .. Specification], [Entity, DataStore, .. Component]),

        // ---- Risk and open points ----
        new(32, Threatens, "Threatens", Risk, "threatens", "is threatened by",
            "The risk would harm this if it happened.", [RiskType], Any),
        new(33, Mitigates, "Mitigates", Risk, "mitigates", "is mitigated by",
            "Makes the risk less likely or less harmful.",
            [.. Decision, .. Requirement, .. Component, TestCase], [RiskType]),
        new(34, Resolves, "Resolves", Risk, "resolves", "is resolved by",
            "The decision settles the open question.", Decision, [OpenQuestion]),
        new(11, ConflictsWith, "Conflicts With", Risk, "conflicts with", "conflicts with",
            "Both cannot hold, so someone has to decide.", Any, Any, Direction: Bidirectional),

        // ---- Verification and lifecycle ----
        new(35, Verifies, "Verifies", Verification, "verifies", "is verified by",
            "A test checks that this is met.",
            [TestCase, .. EarlierTests], [.. Requirement, BusinessRule, Interface, StateMachine, Flow]),
        new(5, Validates, "Validates", Verification, "validates", "is validated by",
            "What people said or experienced confirms it, or contradicts it. For a test, use verifies.",
            ["experience.feedback", "learning.lesson", .. EarlierTests, "plan.evidence"],
            [.. Goal, Assumption, Persona, .. Requirement]),
        new(9, Supersedes, "Supersedes", Verification, "supersedes", "is superseded by",
            "Replaces an earlier item of the same kind.", Any, Any),

        // ---- General ----
        new(10, References, "References", General, "references", "is referenced by",
            "Related in a way nothing else here says. Use it sparingly.", Any, Any),

        // Who made or approved something is recorded on every revision and review, so new designs do not repeat it.
        new(7, GeneratedBy, "Generated By", General, "was generated by", "generated",
            "Who or what produced it. Recorded on every revision already.", Any, Any, Offered: false),
        new(8, ApprovedBy, "Approved By", General, "was approved by", "approved",
            "Who approved it. Recorded on every review already.", Any, Any, Offered: false),
    ];

    private static readonly Dictionary<string, RelationDefinition> ByCode = All.ToDictionary(relation => relation.Code, StringComparer.Ordinal);

    /// <summary>The platform's definition of a relation, or null for one an installation registered itself.</summary>
    public static RelationDefinition? Find(string code) => ByCode.GetValueOrDefault(code);

    /// <summary>Where a relation stands in the catalogue; one an installation registered itself comes after all of them.</summary>
    public static int PositionOf(string code)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].Code, code, StringComparison.Ordinal))
                return i;
        }
        return All.Count;
    }

    /// <summary>The fixed id a platform relation has in every installation.</summary>
    public static RelationTypeId IdOf(RelationDefinition relation) =>
        new(new Guid($"00000000-0000-0000-0000-{relation.Ordinal:x12}"));

    /// <summary>
    /// The active relations a new design may use between two Knowledge types: the specific ones first, then those that
    /// connect anything. Used to say what would work when a relation is refused.
    /// </summary>
    public static IReadOnlyList<string> Between(IEnumerable<RelationType> relations, string sourceTypeId, string targetTypeId) =>
        relations
            .Where(relation => relation.IsActive && Find(relation.Code) is not { Offered: false } && relation.Accepts(sourceTypeId, targetTypeId))
            .OrderBy(relation => relation.AllowedSourceTypeIds.Count + relation.AllowedTargetTypeIds.Count == 0 && !relation.WithinFamily)
            .ThenBy(relation => relation.Code, StringComparer.Ordinal)
            .Select(relation => relation.Code)
            .ToArray();
}
