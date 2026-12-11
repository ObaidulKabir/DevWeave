using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;

namespace DevWeave.Application.Abstractions;

/// <summary>
/// Issues and validates short-lived bearer access tokens that carry a verified tenant/actor identity
/// (SRS TEN-007, GOV-001). A token is minted after a principal authenticates — for agents, by presenting
/// an active credential secret — and is validated by the API authentication middleware to establish the
/// request principal. An agent's token names the credential it was made with, so that the API can refuse it
/// as soon as that credential is revoked, disabled or expired.
/// </summary>
public interface IAccessTokenService
{
    /// <summary>
    /// Mints a signed access token for the given subject with the requested lifetime. An agent's token works only
    /// with the <paramref name="credentialId"/> it was exchanged for.
    /// </summary>
    string Issue(TenantId tenantId, PrincipalId principalId, PrincipalType principalType, TimeSpan lifetime, AgentCredentialId? credentialId = null);

    /// <summary>
    /// Validates a token and returns its subject, or <see langword="null"/> when the token is malformed,
    /// tampered, or expired.
    /// </summary>
    AuthenticatedSubject? Validate(string token);
}

/// <summary>The verified identity produced from a valid access token.</summary>
public sealed record AuthenticatedSubject(
    TenantId TenantId,
    PrincipalId PrincipalId,
    PrincipalType PrincipalType,
    AgentCredentialId? CredentialId = null);