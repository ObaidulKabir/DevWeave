using DevWeave.Application.Abstractions;
using DevWeave.Application.Identity;
using DevWeave.Application.Projects;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Agents;

/// <summary>The role presets an owner can connect an agent with. Each is a fixed set of capabilities.</summary>
public static class AgentPresets
{
    private static readonly AgentCapability[] Planning =
        [AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge, AgentCapability.TraverseRelations];

    private static readonly AgentCapability[] Execution =
        [AgentCapability.ReadKnowledge, AgentCapability.AssembleContext, AgentCapability.ExecuteWorkflow];

    /// <summary>Solo or pilot use: one agent that both plans and executes. Use separate agents once several work in parallel.</summary>
    private static readonly AgentCapability[] Combined = Planning.Union(Execution).ToArray();

    public static IReadOnlyList<string> Names { get; } = ["Planning", "Execution", "Combined"];

    public static bool TryGet(string? name, out IReadOnlyList<AgentCapability> capabilities)
    {
        (capabilities, var found) = name?.Trim().ToLowerInvariant() switch
        {
            "planning" => (Planning, true),
            "execution" => (Execution, true),
            "combined" => (Combined, true),
            _ => (Array.Empty<AgentCapability>(), false),
        };
        return found;
    }

    public static string DefaultLabel(string preset) => preset.Trim().ToLowerInvariant() switch
    {
        "planning" => "mcp-planning",
        "execution" => "mcp-execution",
        _ => "mcp-solo",
    };
}

/// <summary>What to connect: an existing agent or a new one (exactly one), to a project, with these capabilities.</summary>
public sealed record ConnectAgentCommand(
    PrincipalId? AgentId,
    string? NewAgentEmail,
    ProjectId ProjectId,
    IReadOnlyList<AgentCapability> Capabilities,
    Classification Ceiling,
    string Label,
    DateTimeOffset? ExpiresAt);

/// <summary>The agent now ready for the project, the one-time key, and the grants that are in force.</summary>
public sealed record AgentConnection(
    Principal Agent,
    bool AgentCreated,
    AgentCredentialIssued Credential,
    IReadOnlyList<AgentGrant> Grants);

/// <summary>
/// Connects an AI agent to a project in one step: creates the agent when asked, makes it a tenant and project
/// member, proposes and approves the capability grants, and issues a key. Everything happens in one database
/// transaction, so a failure at any point (for example the caller cannot approve grants) leaves nothing
/// behind: no half-registered agent and no key without grants. Creating a new agent is always explicit; an
/// existing agent is reused and a fresh key is issued for it. Re-running it is safe: memberships and grants that
/// are already in force are kept, and a proposed grant is approved rather than duplicated.
/// </summary>
public sealed class ConnectAgent(
    IPrincipalRepository principals,
    IMembershipRepository memberships,
    IProjectMembershipRepository projectMemberships,
    IAgentGrantRepository grants,
    IProjectRepository projects,
    RegisterAgent registerAgent,
    InviteMember inviteMember,
    ActivateMember activateMember,
    GrantProjectMembership grantProjectMembership,
    GrantAgentCapability grantCapability,
    ApproveAgentGrant approveGrant,
    IssueAgentCredential issueCredential,
    ITransactionRunner transactions)
{
    public async Task<AgentConnection> ExecuteAsync(
        TenantId tenantId,
        PrincipalId actorId,
        ConnectAgentCommand command,
        CancellationToken ct = default)
    {
        if ((command.AgentId is null) == string.IsNullOrWhiteSpace(command.NewAgentEmail))
            throw new ArgumentException(
                "Choose an existing agent or give an email to create a new one, not both and not neither.");
        if (command.Capabilities.Count == 0)
            throw new ArgumentException("At least one capability is required.");

        // Look everything up front so a bad id fails before anything is written.
        _ = await projects.GetByIdAsync(tenantId, command.ProjectId, ct)
            ?? throw new NotFoundException($"Project '{command.ProjectId}' was not found within tenant '{tenantId}'.");
        if (command.AgentId is { } existingId)
        {
            var existing = await principals.GetByIdAsync(tenantId, existingId, ct)
                ?? throw new NotFoundException($"Principal '{existingId}' was not found within tenant '{tenantId}'.");
            if (existing.Type != PrincipalType.AiAgent)
                throw new ConflictException($"Principal '{existingId}' is not an AI agent.");
            if (!existing.IsActive)
                throw new ConflictException($"Agent '{existing.Email}' is not active.");
        }

        AgentConnection? result = null;
        await transactions.ExecuteAsync(async innerCt =>
        {
            var created = command.AgentId is null;
            var agent = created
                ? await registerAgent.ExecuteAsync(tenantId, command.NewAgentEmail!.Trim(), innerCt)
                : (await principals.GetByIdAsync(tenantId, command.AgentId!, innerCt))!;

            await EnsureTenantMembershipAsync(tenantId, agent.Id, innerCt);
            await EnsureProjectMembershipAsync(tenantId, command.ProjectId, agent.Id, innerCt);
            await EnsureGrantsAsync(tenantId, actorId, agent.Id, command, innerCt);

            var credential = await issueCredential.ExecuteAsync(tenantId, agent.Id, command.Label, command.ExpiresAt, innerCt);

            var now = DateTimeOffset.UtcNow;
            var inForce = (await grants.ListForAgentAsync(tenantId, agent.Id, innerCt))
                .Where(g => g.IsActive(now) && g.CoversProject(command.ProjectId) && command.Capabilities.Contains(g.Capability))
                .OrderBy(g => g.Capability)
                .ToList();
            result = new AgentConnection(agent, created, credential, inForce);
        }, ct);

        return result!;
    }

    private async Task EnsureTenantMembershipAsync(TenantId tenantId, PrincipalId agentId, CancellationToken ct)
    {
        var current = (await memberships.ListByPrincipalAsync(tenantId, agentId, ct))
            .FirstOrDefault(m => m.Status != MembershipStatus.Revoked);

        if (current is null)
        {
            var invited = await inviteMember.ExecuteAsync(tenantId, agentId, MembershipRole.Member, ct);
            await activateMember.ExecuteAsync(tenantId, invited.Id, ct);
        }
        else if (current.Status == MembershipStatus.Invited)
        {
            await activateMember.ExecuteAsync(tenantId, current.Id, ct);
        }
    }

    private async Task EnsureProjectMembershipAsync(TenantId tenantId, ProjectId projectId, PrincipalId agentId, CancellationToken ct)
    {
        var member = (await projectMemberships.ListByPrincipalAsync(tenantId, agentId, ct))
            .Any(m => m.ProjectId == projectId && m.Status == ProjectMembershipStatus.Active);
        if (!member)
            await grantProjectMembership.ExecuteAsync(tenantId, projectId, agentId, ProjectRole.Member, ct);
    }

    private async Task EnsureGrantsAsync(
        TenantId tenantId,
        PrincipalId actorId,
        PrincipalId agentId,
        ConnectAgentCommand command,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var existing = await grants.ListForAgentAsync(tenantId, agentId, ct);

        foreach (var capability in command.Capabilities)
        {
            // Already in force for this project (project-scoped or tenant-wide): nothing to do.
            if (existing.Any(g => g.Capability == capability && g.CoversProject(command.ProjectId) && g.IsActive(now)))
                continue;

            // Proposed earlier but never approved: approve it instead of proposing a duplicate.
            var pending = existing.FirstOrDefault(g =>
                g.Capability == capability && g.ProjectId == command.ProjectId && g.Status == AgentGrantStatus.Proposed);
            var grant = pending
                ?? await grantCapability.ExecuteAsync(
                    tenantId, agentId, command.ProjectId, capability, expiresAt: null, command.Ceiling, ct);

            await approveGrant.ExecuteAsync(tenantId, grant.Id, actorId, ct);
        }
    }
}
