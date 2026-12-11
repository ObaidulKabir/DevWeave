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
    private static readonly ControlMode[] OffOrWatch = [ControlMode.Off, ControlMode.Watch];
    private const string EnforceNeedsApp = "Enforce needs the DevWeave GitHub App, which comes with phase 3.";
    private const string NeedsApp = "Needs the DevWeave GitHub App, which comes with phase 3.";

    /// <summary>In the order people read them.</summary>
    public static IReadOnlyList<AgentControlInfo> All { get; } =
    [
        new(AgentControl.AgentPointers, "Agents add repositories",
            "An agent can add a repository, branch and commit that campaigns start from. Watch marks what agents add, so that you see it. With Enforce it waits until an Owner or Admin accepts it.",
            [ControlMode.Off, ControlMode.Watch, ControlMode.Enforce], null),
        new(AgentControl.LeaseBranch, "Push to the branch of the lease",
            "Each lease has a branch of its own. Watch notes pushes for leased work that go to another branch. GitHub does not say who is an agent, so a person's push can be noted as well.",
            OffOrWatch, EnforceNeedsApp),
        new(AgentControl.LiveLease, "Push only while holding a live lease",
            "Watch notes a push to the branch of a lease that has ended.", OffOrWatch, "Enforce comes with push access through DevWeave, in release R2."),
        new(AgentControl.LeaseScope, "Stay inside the scope of the lease",
            "Watch notes a push that changes files outside the ones the lease names.", OffOrWatch, EnforceNeedsApp),
        new(AgentControl.ChangeSetsFromGitHub, "Take change sets from GitHub",
            "DevWeave records what is pushed to the branch of a lease itself, and says when a commit an agent reported never reached GitHub.", OffOrWatch, null),
        new(AgentControl.PinnedCommit, "Start from the pinned commit", "A branch contains the commit its campaign is pinned to.", OnlyOff,
            "DevWeave does not offer this: GitHub answers it only to an app that may read code, and DevWeave never reads code."),
        new(AgentControl.MergeCheck, "Merge only with DevWeave's check", "GitHub merges a pull request only when DevWeave's check passes.", OnlyOff, NeedsApp),
        new(AgentControl.HumanReview, "A person reviews before merge", "A pull request is merged only after a person, not an agent, approved it.", OnlyOff, NeedsApp),
        new(AgentControl.PushAccess, "Push access through DevWeave", "Agents get short-lived push access from DevWeave, only while they hold a lease.", OnlyOff, "Planned for release R2."),
    ];

    public static AgentControlInfo Of(AgentControl control) => All.Single(info => info.Control == control);

    /// <summary>What has to be done in this project first, or null when the control can be turned on.</summary>
    public static string? MissingFor(AgentControl control, IEnumerable<RepositoryConnection> connections)
    {
        if (!WatchPushes.Controls.Contains(control))
            return null;
        var connected = connections.Where(connection => connection.IsConnected).ToArray();
        return connected.Length == 0 ? "Connect a GitHub repository first, under Repositories."
            : control == AgentControl.LeaseScope && !connected.Any(connection => connection.ChangedPaths)
                ? "Allow DevWeave to read the names of changed files first, under Repositories > GitHub."
                : null;
    }

    /// <summary>What the rules in force ask of an agent, one sentence each. Empty when no control is on.</summary>
    public static IReadOnlyList<string> ForAgents(SourceControlPolicy? policy)
    {
        if (policy is null)
            return [];
        var rules = new List<string>();
        if (policy.ModeOf(AgentControl.AgentPointers) is var pointers and not ControlMode.Off)
            rules.Add(pointers == ControlMode.Watch
                ? "The people of this project are shown every repository pointer you register with register_codebase_target or in a plan. Register only one that the work needs."
                : "A repository pointer you register with register_codebase_target or in a plan waits until an Owner or Admin accepts it. " +
                  "Until then list_codebase_targets leaves it out and no campaign can start from it. Do not register it again: ask the Owner to look at Source control.");
        if (policy.ModeOf(AgentControl.LeaseBranch) != ControlMode.Off)
            rules.Add("Push work you hold a lease on only to the branch of that lease: branch in the answer of request_assignment, for example devweave/W-12-1f3a9c2e. " +
                "Open your pull request from it. Its name already contains the work. Pushes to another branch are shown to the people of this project.");
        if (policy.ModeOf(AgentControl.LiveLease) != ControlMode.Off)
            rules.Add("Do not push to the branch of a lease that has ended. Renew the lease with heartbeat_lease in time, or take a new one, which has a new branch.");
        if (policy.ModeOf(AgentControl.LeaseScope) != ControlMode.Off)
            rules.Add("Change only files inside the resourceScope of your lease. Write the scope as files and folders separated by commas, for example src/Shop, tests/Shop, " +
                "because DevWeave compares it with what you push. If you need other files, take a lease that names them.");
        if (policy.ModeOf(AgentControl.ChangeSetsFromGitHub) != ControlMode.Off)
            rules.Add("DevWeave records what you push to the branch of your lease, and compares it with what you report. Push first, then submit_change_set with that commit.");
        return rules;
    }
}
