using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.SourceControl;

public enum FindingOutcome
{
    /// <summary>It breaks the rule.</summary>
    Flagged = 1,
    /// <summary>DevWeave could not tell, and says why.</summary>
    Unknown = 2,
    /// <summary>It broke the rule and was stopped.</summary>
    Blocked = 3,
}

/// <summary>Something DevWeave noticed about a push while a control was on (ADR-003). What keeps to the rules is not written down.</summary>
public sealed class SourceControlFinding
{
    public const int MaxSays = 500;

    public Guid Id { get; private set; }
    public TenantId TenantId { get; private set; } = default!;
    public ProjectId ProjectId { get; private set; } = default!;
    public RepositoryConnectionId ConnectionId { get; private set; } = default!;
    public AgentControl Control { get; private set; }
    public ControlMode Mode { get; private set; }
    public FindingOutcome Outcome { get; private set; }
    public string Branch { get; private set; } = string.Empty;
    public string CommitSha { get; private set; } = string.Empty;
    /// <summary>The work and the lease it is about, when DevWeave knows them.</summary>
    public WorkPackageId? WorkPackageId { get; private set; }
    public LeaseId? LeaseId { get; private set; }
    /// <summary>The agent that holds or held the lease. Whoever pushed may be somebody else: GitHub does not say who is an agent.</summary>
    public PrincipalId? AgentId { get; private set; }
    public string Says { get; private set; } = string.Empty;
    public DateTimeOffset SeenAt { get; private set; }

    private SourceControlFinding() { }

    public static SourceControlFinding Note(RepositoryConnection connection, AgentControl control, ControlMode mode, FindingOutcome outcome,
        string branch, string commitSha, WorkPackageId? workPackageId, LeaseId? leaseId, PrincipalId? agentId, string says, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(),
            TenantId = connection.TenantId,
            ProjectId = connection.ProjectId,
            ConnectionId = connection.Id,
            Control = control,
            Mode = mode,
            Outcome = outcome,
            Branch = branch,
            CommitSha = commitSha,
            WorkPackageId = workPackageId,
            LeaseId = leaseId,
            AgentId = agentId,
            Says = says.Length <= MaxSays ? says : says[..(MaxSays - 1)] + "…",
            SeenAt = at,
        };
}
