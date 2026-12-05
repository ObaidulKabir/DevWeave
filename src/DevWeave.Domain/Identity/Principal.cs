namespace DevWeave.Domain.Identity;

public sealed class Principal
{
    /// <summary>Short owner-assigned name. Matches a project key, which is the nearby identity-length limit.</summary>
    public const int MaxAliasLength = 100;

    public PrincipalId Id { get; }
    public TenantId TenantId { get; }
    public string Email { get; private set; }
    public string? Alias { get; private set; }
    public PrincipalType Type { get; }
    public bool IsActive { get; private set; }

    private Principal(PrincipalId id, TenantId tenantId, string email, PrincipalType type, bool isActive, string? alias = null)
    {
        Id = id;
        TenantId = tenantId;
        Email = email;
        Type = type;
        IsActive = isActive;
        Alias = alias;
    }

    public static Principal Create(TenantId tenantId, string email, PrincipalType type)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Email is required.", nameof(email));

        return new Principal(PrincipalId.New(), tenantId, email, type, isActive: true);
    }

    public void Revoke()
    {
        IsActive = false;
    }

    /// <summary>
    /// Sets the short name an Owner uses to recognize this agent. Email stays the stable identity.
    /// </summary>
    public void AssignAlias(string alias)
    {
        if (Type != PrincipalType.AiAgent)
            throw new InvalidOperationException("An alias belongs to an agent principal.");

        if (string.IsNullOrWhiteSpace(alias))
            throw new ArgumentException("Alias is required.", nameof(alias));

        var trimmed = alias.Trim();
        if (trimmed.Length > MaxAliasLength)
            throw new ArgumentException($"Alias cannot exceed {MaxAliasLength} characters.", nameof(alias));

        Alias = trimmed;
    }
}
