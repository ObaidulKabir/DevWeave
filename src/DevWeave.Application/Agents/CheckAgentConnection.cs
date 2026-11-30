using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Agents;

/// <summary>Outcome of <see cref="CheckAgentConnection"/>; Agent is set once the principal resolves to an AI agent.</summary>
public sealed record AgentConnectionCheck(IReadOnlyList<CredentialDiagnosisStage> Stages, Principal? Agent)
{
    /// <summary>True when nothing failed. The secret stage is always skipped, so it does not count.</summary>
    public bool Passed => Stages.All(s => s.Status != "failed");
}

/// <summary>
/// Tells an authenticated human owner whether an agent is set up to reach a project over MCP, without
/// needing any key secret: the agent is active, has a usable credential, belongs to the project and holds
/// an approved grant. It complements <see cref="DiagnoseAgentCredential"/>, which checks one secret that
/// the owner still has. The secret itself can never be re-checked later because it is shown only once.
/// </summary>
public sealed class CheckAgentConnection
{
    private readonly IPrincipalRepository _principals;
    private readonly IAgentCredentialRepository _credentials;
    private readonly IProjectMembershipRepository _projectMemberships;
    private readonly IAgentGrantRepository _grants;

    public CheckAgentConnection(
        IPrincipalRepository principals,
        IAgentCredentialRepository credentials,
        IProjectMembershipRepository projectMemberships,
        IAgentGrantRepository grants)
    {
        _principals = principals;
        _credentials = credentials;
        _projectMemberships = projectMemberships;
        _grants = grants;
    }

    public async Task<AgentConnectionCheck> ExecuteAsync(
        TenantId tenantId,
        PrincipalId agentId,
        ProjectId projectId,
        CancellationToken ct = default)
    {
        var stages = new List<CredentialDiagnosisStage>();

        var agent = await _principals.GetByIdAsync(tenantId, agentId, ct);
        if (agent is null || agent.Type != PrincipalType.AiAgent)
        {
            stages.Add(new("agent", "failed", "No AI agent with this id exists in this tenant."));
            Skip(stages, "credential", "project-membership", "grants");
            stages.Add(SecretNote());
            return new(stages, null);
        }

        if (!agent.IsActive)
            stages.Add(new("agent", "failed", $"Agent {agent.Email} is not active, so none of its keys work."));
        else
            stages.Add(new("agent", "passed", $"Agent {agent.Email} is active."));

        var now = DateTimeOffset.UtcNow;
        var credentials = await _credentials.ListForAgentAsync(tenantId, agentId, ct);
        stages.Add(DescribeCredentials(credentials, now));

        var membership = (await _projectMemberships.ListByPrincipalAsync(tenantId, agentId, ct))
            .FirstOrDefault(m => m.ProjectId == projectId && m.Status == ProjectMembershipStatus.Active);
        stages.Add(membership is not null
            ? new("project-membership", "passed", "The agent is an active member of this project.")
            : new("project-membership", "failed", "The agent is not an active member of this project. Add it to the project first."));

        stages.Add(DescribeGrants(await _grants.ListForAgentAsync(tenantId, agentId, ct), projectId, now));
        stages.Add(SecretNote());

        return new(stages, agent);
    }

    private static CredentialDiagnosisStage DescribeCredentials(IReadOnlyList<AgentCredential> credentials, DateTimeOffset now)
    {
        var usable = credentials.Count(c => c.IsActive(now));
        if (usable > 0)
            return new("credential", "passed", $"{usable} usable key(s): active and not expired.");

        if (credentials.Count == 0)
            return new("credential", "failed", "This agent has no keys. Issue one.");

        var revoked = credentials.Count(c => c.Status == AgentCredentialStatus.Revoked);
        var disabled = credentials.Count(c => c.Status == AgentCredentialStatus.Disabled);
        var expired = credentials.Count(c => c.Status == AgentCredentialStatus.Active && !c.IsActive(now));
        return new("credential", "failed",
            $"No usable key: {revoked} revoked, {disabled} disabled, {expired} expired. Enable one or issue a new key.");
    }

    private static CredentialDiagnosisStage DescribeGrants(IReadOnlyList<AgentGrant> grants, ProjectId projectId, DateTimeOffset now)
    {
        var forProject = grants.Where(g => g.CoversProject(projectId)).ToList();
        var active = forProject
            .Where(g => g.IsActive(now))
            .Select(g => g.Capability.ToString())
            .Distinct()
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();
        if (active.Count > 0)
            return new("grants", "passed", $"Active grants for this project: {string.Join(", ", active)}.");

        var pending = forProject.Count(g => g.Status == AgentGrantStatus.Proposed);
        return pending > 0
            ? new("grants", "failed", $"{pending} grant(s) are proposed but not approved. Approve them on the Agents page.")
            : new("grants", "failed", "This agent has no active grants for the project. Apply a Planning, Execution or combined preset.");
    }

    private static CredentialDiagnosisStage SecretNote() =>
        new("secret", "skipped",
            "A key's secret is shown once and not stored, so it cannot be re-checked here. Use Test this key right after issuing, or rotate the key for a new secret.");

    private static void Skip(List<CredentialDiagnosisStage> stages, params string[] names)
    {
        foreach (var name in names)
            stages.Add(new(name, "skipped", "Not checked because an earlier stage failed."));
    }
}
