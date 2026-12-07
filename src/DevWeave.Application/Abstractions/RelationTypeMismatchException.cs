namespace DevWeave.Application.Abstractions;

/// <summary>
/// Raised when a relationship violates a relation-type rule that is not a missing entity: an unknown
/// or inactive relation type (BR-007), an endpoint-type mismatch (REL-002/SCH-007), or a cardinality
/// violation (SCH-007), or a relationship that is already recorded. Carries a stable machine-readable <see cref="Code"/> so the API can map the
/// violation to a precise error body.
/// </summary>
public sealed class RelationTypeMismatchException : Exception
{
    public RelationTypeMismatchException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }

    /// <summary>
    /// True when the request is fine and what the project holds stands in its way, such as a relationship that already
    /// exists; false when the request itself can never be allowed.
    /// </summary>
    public bool IsConflict => Code is not ("unknown-relation-type" or "endpoint-type-not-allowed" or "self-relationship" or "replaces-other-items");
}