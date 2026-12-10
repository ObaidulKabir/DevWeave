using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.SourceControl;

/// <summary>How far a control goes (ADR-003).</summary>
public enum ControlMode
{
    /// <summary>DevWeave does nothing.</summary>
    Off = 0,
    /// <summary>DevWeave looks and says what breaks the rule. It never blocks.</summary>
    Watch = 1,
    /// <summary>What breaks the rule is stopped.</summary>
    Enforce = 2,
}

/// <summary>What a project can control about how agents use GitHub. The letters are those of docs/proposals/source-control-governance.md.</summary>
public enum AgentControl
{
    /// <summary>A: push only to the branch of one's lease.</summary>
    LeaseBranch = 1,
    /// <summary>B: push only while holding a live lease.</summary>
    LiveLease = 2,
    /// <summary>C: stay inside the lease's scope.</summary>
    LeaseScope = 3,
    /// <summary>D: start from the pinned commit.</summary>
    PinnedCommit = 4,
    /// <summary>E: take change sets from GitHub.</summary>
    ChangeSetsFromGitHub = 5,
    /// <summary>F: merge only with DevWeave's check.</summary>
    MergeCheck = 6,
    /// <summary>G: a person reviews before merge.</summary>
    HumanReview = 7,
    /// <summary>H: push access through DevWeave.</summary>
    PushAccess = 8,
    /// <summary>I: agents add repository pointers.</summary>
    AgentPointers = 9,
}

/// <summary>
/// One version of a project's rules for how agents use GitHub. A change makes the next version and leaves this one as it is, so
/// people can always see which rules held when, who set them and why. A project without any has every control off.
/// </summary>
public sealed class SourceControlPolicy
{
    public const int MaxReason = 500;

    public Guid Id { get; private set; }
    public TenantId TenantId { get; private set; } = default!;
    public ProjectId ProjectId { get; private set; } = default!;
    /// <summary>1 for the first one, then one more each time.</summary>
    public int Version { get; private set; }
    /// <summary>The controls that are not off.</summary>
    public IReadOnlyDictionary<AgentControl, ControlMode> Modes { get; private set; } = new Dictionary<AgentControl, ControlMode>();
    public PrincipalId ChangedBy { get; private set; } = default!;
    public DateTimeOffset ChangedAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;

    private SourceControlPolicy() { }

    /// <summary>The version after <paramref name="previous"/>, or the first one. Controls that are not named keep their mode.</summary>
    public static SourceControlPolicy Next(TenantId tenantId, ProjectId projectId, SourceControlPolicy? previous,
        IReadOnlyDictionary<AgentControl, ControlMode> changes, PrincipalId actor, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Say why the rules change.");
        if (reason.Trim().Length > MaxReason)
            throw new ArgumentException($"The reason can have at most {MaxReason} characters.");
        var modes = new Dictionary<AgentControl, ControlMode>(previous?.Modes ?? new Dictionary<AgentControl, ControlMode>());
        foreach (var (control, mode) in changes)
            modes[control] = mode;
        return new SourceControlPolicy
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProjectId = projectId,
            Version = (previous?.Version ?? 0) + 1,
            Modes = modes.Where(entry => entry.Value != ControlMode.Off).ToDictionary(),
            ChangedBy = actor,
            ChangedAt = DateTimeOffset.UtcNow,
            Reason = reason.Trim(),
        };
    }

    public ControlMode ModeOf(AgentControl control) => Modes.GetValueOrDefault(control, ControlMode.Off);
}
