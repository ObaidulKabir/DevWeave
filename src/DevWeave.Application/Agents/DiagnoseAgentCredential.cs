using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;

namespace DevWeave.Application.Agents;

/// <summary>One checked step of a credential diagnosis. Status is passed, failed or skipped.</summary>
public sealed record CredentialDiagnosisStage(string Name, string Status, string Detail);

/// <summary>Outcome of <see cref="DiagnoseAgentCredential"/>; Agent is set once the credential resolves to one.</summary>
public sealed record CredentialDiagnosis(IReadOnlyList<CredentialDiagnosisStage> Stages, Principal? Agent)
{
    public bool Passed => Stages.All(s => s.Status == "passed");
}

/// <summary>
/// Tells an authenticated human owner which stage of a credential exchange would fail and why. The
/// anonymous exchange keeps its opaque 401; this use case is only reachable from a human tenant context,
/// where the tenant already owns every credential it can name (AGT-002, TEN-007).
/// </summary>
public sealed class DiagnoseAgentCredential
{
    private readonly IPrincipalRepository _principals;
    private readonly IAgentCredentialRepository _credentials;
    private readonly ISecretHasher _hasher;

    public DiagnoseAgentCredential(
        IPrincipalRepository principals,
        IAgentCredentialRepository credentials,
        ISecretHasher hasher)
    {
        _principals = principals;
        _credentials = credentials;
        _hasher = hasher;
    }

    public async Task<CredentialDiagnosis> ExecuteAsync(
        TenantId tenantId,
        AgentCredentialId credentialId,
        string secret,
        CancellationToken ct = default)
    {
        var stages = new List<CredentialDiagnosisStage>();

        var credential = await _credentials.GetByIdAsync(tenantId, credentialId, ct);
        if (credential is null)
        {
            stages.Add(new("credential", "failed", "No credential with this id exists in this tenant. Check the credential id, not the agent id."));
            Skip(stages, "agent", "status", "secret");
            return new(stages, null);
        }

        stages.Add(new("credential", "passed", $"Credential {credential.Label} found."));

        var agent = await _principals.GetByIdAsync(tenantId, credential.AgentId, ct);
        if (agent is null || agent.Type != PrincipalType.AiAgent)
        {
            stages.Add(new("agent", "failed", "The owning principal of this credential is missing or is not an AI agent."));
            Skip(stages, "status", "secret");
            return new(stages, null);
        }

        stages.Add(new("agent", "passed", $"Owned by agent {agent.Email}."));

        var statusFailure = credential.Status switch
        {
            AgentCredentialStatus.Revoked => "The credential is revoked. Issue a new key; revocation is permanent.",
            AgentCredentialStatus.Disabled => "The credential is disabled. Enable it or issue a new key.",
            _ when !credential.IsActive(DateTimeOffset.UtcNow) => $"The credential expired at {credential.ExpiresAt:u}. Rotate it or issue a new key.",
            _ => null,
        };

        if (statusFailure is not null)
        {
            stages.Add(new("status", "failed", statusFailure));
            Skip(stages, "secret");
            return new(stages, agent);
        }

        stages.Add(new("status", "passed", "The credential is active and not expired."));

        if (string.IsNullOrEmpty(secret))
        {
            stages.Add(new("secret", "failed", "No secret was supplied."));
            return new(stages, agent);
        }

        if (!_hasher.Verify(secret, credential.SecretHash))
        {
            stages.Add(new("secret", "failed", "The secret does not match this credential. It is shown only once at issuance; rotate the key if it is lost."));
            return new(stages, agent);
        }

        stages.Add(new("secret", "passed", "The secret matches."));
        return new(stages, agent);
    }

    private static void Skip(List<CredentialDiagnosisStage> stages, params string[] names)
    {
        foreach (var name in names)
            stages.Add(new(name, "skipped", "Not checked because an earlier stage failed."));
    }
}
