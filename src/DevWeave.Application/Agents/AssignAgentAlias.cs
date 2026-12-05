using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;

namespace DevWeave.Application.Agents;

/// <summary>
/// Sets the short name a tenant Owner uses to recognize an agent. Email stays the stable identity.
/// </summary>
public sealed class AssignAgentAlias
{
    private readonly IPrincipalRepository _principals;
    private readonly IMembershipRepository _memberships;
    private readonly IUnitOfWork _unitOfWork;

    public AssignAgentAlias(
        IPrincipalRepository principals,
        IMembershipRepository memberships,
        IUnitOfWork unitOfWork)
    {
        _principals = principals;
        _memberships = memberships;
        _unitOfWork = unitOfWork;
    }

    public async Task<Principal> ExecuteAsync(
        TenantId tenantId,
        PrincipalId agentId,
        PrincipalId actorId,
        string alias,
        CancellationToken ct = default)
    {
        await AgentAuthority.EnsureHumanOwnerAsync(
            _principals, _memberships, tenantId, actorId, "assign an agent alias", ct);

        var agent = await _principals.GetByIdAsync(tenantId, agentId, ct)
            ?? throw new NotFoundException($"Agent '{agentId}' was not found within tenant '{tenantId}'.");

        if (agent.Type != PrincipalType.AiAgent)
            throw new ConflictException("An alias belongs to an agent principal.");

        try
        {
            agent.AssignAlias(alias);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }

        await _unitOfWork.SaveChangesAsync(ct);
        return agent;
    }
}
