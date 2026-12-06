using DevWeave.Domain.Relations;

namespace DevWeave.Application.Relations;

/// <summary>
/// Says why a relation cannot connect two Knowledge types and which relations can, in either direction, so whoever asked
/// can correct it without looking the rules up.
/// </summary>
public static class RelationRefusal
{
    public static string Describe(IReadOnlyList<RelationType> relations, string code, string sourceTypeId, string targetTypeId)
    {
        var text = $"Relation type '{code}' does not allow '{sourceTypeId}' to '{targetTypeId}'.";
        var forward = RelationCatalogue.Between(relations, sourceTypeId, targetTypeId);
        if (forward.Count > 0)
            text += $" Allowed in this direction: {string.Join(", ", forward)}.";

        // The other way round, only the relations that say something this direction cannot.
        var reverse = RelationCatalogue.Between(relations, targetTypeId, sourceTypeId).Except(forward, StringComparer.Ordinal).ToArray();
        if (reverse.Length > 0)
            text += $" Allowed from '{targetTypeId}' to '{sourceTypeId}': {string.Join(", ", reverse)}.";
        return text;
    }
}
