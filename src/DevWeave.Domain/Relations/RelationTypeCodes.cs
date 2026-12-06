namespace DevWeave.Domain.Relations;

/// <summary>
/// The codes of the platform's relations. <see cref="Canonical"/> is the list SRS REL-003 mandates; the others were added
/// by the design catalogue. <see cref="RelationCatalogue"/> says what each means and what it may connect.
/// </summary>
public static class RelationTypeCodes
{
    public const string Contains = "contains";
    public const string DependsOn = "depends_on";
    public const string Satisfies = "satisfies";
    public const string Implements = "implements";
    public const string Validates = "validates";
    public const string DerivedFrom = "derived_from";
    public const string GeneratedBy = "generated_by";
    public const string ApprovedBy = "approved_by";
    public const string Supersedes = "supersedes";
    public const string References = "references";
    public const string ConflictsWith = "conflicts_with";

    public const string ContributesTo = "contributes_to";
    public const string Serves = "serves";
    public const string Refines = "refines";
    public const string BasedOn = "based_on";
    public const string AssociatesWith = "associates_with";
    public const string Triggers = "triggers";
    public const string ParticipatesIn = "participates_in";
    public const string Emits = "emits";
    public const string ReactsTo = "reacts_to";
    public const string Reads = "reads";
    public const string Writes = "writes";
    public const string Stores = "stores";
    public const string FlowsTo = "flows_to";
    public const string Exposes = "exposes";
    public const string Uses = "uses";
    public const string RunsOn = "runs_on";
    public const string Governs = "governs";
    public const string Grants = "grants";
    public const string Holds = "holds";
    public const string Protects = "protects";
    public const string Threatens = "threatens";
    public const string Mitigates = "mitigates";
    public const string Resolves = "resolves";
    public const string Verifies = "verifies";

    /// <summary>The eleven relations SRS REL-003 mandates.</summary>
    public static readonly IReadOnlyList<string> Canonical =
    [
        Contains,
        DependsOn,
        Satisfies,
        Implements,
        Validates,
        DerivedFrom,
        GeneratedBy,
        ApprovedBy,
        Supersedes,
        References,
        ConflictsWith,
    ];
}