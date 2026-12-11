namespace DevWeave.Domain.Coordination;

/// <summary>What a new plan version means for work that is already going on.</summary>
public enum PlanVersionKind
{
    /// <summary>Additions and details. Only work whose own requirement changed is held up, until its agent has read the new text.</summary>
    Minor = 1,

    /// <summary>A new direction. Whatever the change reaches stops until an Owner or Admin decides.</summary>
    Major = 2,
}
