namespace DevWeave.Domain.Coordination;

/// <summary>
/// Two plan versions carry the same knowledge when they freeze the same revision ids.
/// A new baseline id alone is not a change to what an agent implements.
/// </summary>
public static class PlanRevisionSets
{
    public static bool Equal(IReadOnlyCollection<Guid> left, IReadOnlyCollection<Guid> right)
    {
        if (left.Count != right.Count)
            return false;
        if (left.Count == 0)
            return true;

        var set = left as IReadOnlySet<Guid> ?? left.ToHashSet();
        return right.All(set.Contains);
    }
}
