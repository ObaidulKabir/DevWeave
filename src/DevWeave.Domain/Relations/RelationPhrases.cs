namespace DevWeave.Domain.Relations;

/// <summary>
/// How a relation reads from each end, so people and agents say the same thing. The phrase reads from the source
/// ("this component satisfies that requirement"); the inverse reads from the target ("that requirement is satisfied
/// by this component"). A symmetric relation has the same phrase both ways.
/// </summary>
public static class RelationPhrases
{
    /// <summary>The relation read from its source. Codes without a phrase read as their words ("blocked_by" → "blocked by").</summary>
    public static string Phrase(string code) =>
        RelationCatalogue.Find(code)?.Phrase ?? code.Replace('_', ' ');

    /// <summary>The relation read from its target, or null when none is recorded for the code.</summary>
    public static string? Inverse(string code) =>
        RelationCatalogue.Find(code)?.Inverse;
}
