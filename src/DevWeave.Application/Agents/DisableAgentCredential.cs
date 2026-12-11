using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;

namespace DevWeave.Application.Agents;

/// <summary>
/// Temporarily suspends an agent credential without revoking it (SRS AGT-002). Requires human
/// Owner/Admin authority.
/// </summary>
public sealed class DisableAgentCredential
{
    private readonly IAgentCredentialRepository _credentials;
    private readonly IPrincipalRepository _principals;
    private readonly IMembershipRepository _memberships;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditRepository? _audit;

    public DisableAgentCredential(
        IAgentCredentialRepository credentials,
        IPrincipalRepository principals,
        IMembershipRepository memberships,
        IUnitOfWork unitOfWork,
        IAuditRepository? audit = null)
    {
        _credentials = credentials;
        _principals = principals;
        _memberships = memberships;
        _unitOfWork = unitOfWork;
        _audit = audit;
    }

    public async Task<AgentCredential> ExecuteAsync(
        TenantId tenantId,
        PrincipalId agentId,
        AgentCredentialId credentialId,
        PrincipalId actorId,
        CancellationToken ct = default)
    {
        await AgentAuthority.EnsureHumanAdminAsync(
            _principals, _memberships, tenantId, actorId, "disable agent credentials", ct);

        var credential = await _credentials.GetByIdAsync(tenantId, credentialId, ct)
            ?? throw new NotFoundException($"Agent credential '{credentialId}' was not found within tenant '{tenantId}'.");

        if (credential.AgentId != agentId)
            throw new NotFoundException($"Agent credential '{credentialId}' does not belong to agent '{agentId}'.");

        try
        {
            credential.Disable();
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }

        await AgentAccessAudit.KeyAsync(_audit, credential, actorId, "agent.key.disabled", ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return credential;
    }
}