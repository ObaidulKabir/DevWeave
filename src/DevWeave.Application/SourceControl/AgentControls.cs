using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// The controls as people read them, and the modes each one has today. A mode that is not built, or that needs something DevWeave
/// does not have yet, is not offered, and <see cref="Needs"/> says what is missing.
/// </summary>
public sealed record AgentControlInfo(AgentControl Control, string Name, string Says, IReadOnlyList<ControlMode> Modes, string? Needs);

public static class AgentControls
{
    private static readonly ControlMode[] OnlyOff = [ControlMode.Off];
    private const string NotWatchedYet = "DevWeave does not listen to pushes yet.";
    private const string NeedsApp = "Needs the DevWeave GitHub App, which comes with phase 3.";

    /// <summary>In the order people read them.</summary>
    public static IReadOnlyList<AgentControlInfo> All { get; } =
    [
        new(AgentControl.AgentPointers, "Agents add repositories",
            "An agent can add a repository, branch and commit that campaigns start from. Watch marks what agents add, so that you see it. With Enforce it waits until an Owner or Admin accepts it.",
            [ControlMode.Off, ControlMode.Watch, ControlMode.Enforce], null),
        new(AgentControl.LeaseBranch, "Push to the branch of the lease", "Each lease has a branch of its own, and an agent pushes nowhere else.", OnlyOff, NotWatchedYet),
        new(AgentControl.LiveLease, "Push only while holding a live lease", "An agent stops pushing when its lease has ended.", OnlyOff, NotWatchedYet),
        new(AgentControl.LeaseScope, "Stay inside the scope of the lease", "An agent changes only the files its lease names.", OnlyOff, NotWatchedYet),
        new(AgentControl.ChangeSetsFromGitHub, "Take change sets from GitHub", "DevWeave records what was pushed itself instead of taking the agent's word.", OnlyOff, NotWatchedYet),
        new(AgentControl.PinnedCommit, "Start from the pinned commit", "A branch contains the commit its campaign is pinned to.", OnlyOff,
            "Needs the DevWeave GitHub App, which comes with phase 3: only GitHub can say whether a branch contains a commit."),
        new(AgentControl.MergeCheck, "Merge only with DevWeave's check", "GitHub merges a pull request only when DevWeave's check passes.", OnlyOff, NeedsApp),
        new(AgentControl.HumanReview, "A person reviews before merge", "A pull request is merged only after a person, not an agent, approved it.", OnlyOff, NeedsApp),
        new(AgentControl.PushAccess, "Push access through DevWeave", "Agents get short-lived push access from DevWeave, only while they hold a lease.", OnlyOff, "Planned for release R2."),
    ];

    public static AgentControlInfo Of(AgentControl control) => All.Single(info => info.Control == control);

    /// <summary>What the rules in force ask of an agent, one sentence each. Empty when no control is on.</summary>
    public static IReadOnlyList<string> ForAgents(SourceControlPolicy? policy) =>
        policy?.ModeOf(AgentControl.AgentPointers) switch
        {
            ControlMode.Watch => ["The people of this project are shown every repository pointer you register with register_codebase_target or in a plan. Register only one that the work needs."],
            ControlMode.Enforce => ["A repository pointer you register with register_codebase_target or in a plan waits until an Owner or Admin accepts it. " +
                "Until then list_codebase_targets leaves it out and no campaign can start from it. Do not register it again: ask the Owner to look at Source control."],
            _ => [],
        };
}
