using System.Text.RegularExpressions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;

namespace DevWeave.Application.Lifecycle;

/// <summary>What somebody did to a piece of work. <see cref="Kind"/> says it for code, <see cref="What"/> for whoever reads it.</summary>
public sealed record WorkEvent(WorkEventKind Kind, PrincipalId Actor, string What, string? Reason, DateTimeOffset At);

public enum WorkEventKind
{
    Started,
    Progress,
    TakenOver,
    Finished,
    Stuck,
    Failed,
    GivenBack,
    /// <summary>Somebody else ended the claim.</summary>
    TakenAway,
    /// <summary>Agents had given it back too often, and a person wants them to try again.</summary>
    OfferedAgain,
    SentBack,
    Checked,
    Approved,
    NotAccepted,
    Cancelled,
    Planned,
}

/// <summary>
/// Tells the recorded changes of a work item as things people and agents did, oldest first. One action can change several
/// facts at once: a reviewer who sends work back did one thing, not four, so the changes that only follow from another are
/// left out. Studio tells it the same way (web/studio/src/lib/workStatus.ts).
/// </summary>
public static partial class WorkHistory
{
    public static IReadOnlyList<WorkEvent> Tell(IEnumerable<WorkItemTransition> transitions)
    {
        var ordered = transitions.OrderBy(change => change.Version).ToArray();
        var events = new List<WorkEvent>();
        PrincipalId? holder = null;
        for (var i = 0; i < ordered.Length; i++)
        {
            var change = ordered[i];
            void Add(WorkEventKind kind, string what) => events.Add(new WorkEvent(kind, change.ActorId, what, WithoutSystemWords(change.Reason), change.RecordedAt));

            if (change.Dimension == WorkItemTransitionDimension.Reported && change.ToState == nameof(ReportedExecutionState.InProgress))
            {
                // Sent back by a reviewer: reopened and released in one go.
                var next = Array.FindIndex(ordered, i + 1, later => later.Dimension == WorkItemTransitionDimension.Reported);
                if (change.FromState != nameof(ReportedExecutionState.NotStarted) && next > 0 && ordered[next] is { } release &&
                    release.ToState == nameof(ReportedExecutionState.NotStarted) && release.ActorId == change.ActorId && release.Reason == change.Reason)
                {
                    Add(WorkEventKind.SentBack, "sent it back");
                    i = next;
                    holder = null;
                    continue;
                }
                var takenOver = change.FromState == nameof(ReportedExecutionState.InProgress) && holder is not null && holder != change.ActorId;
                holder = change.ActorId;
                if (takenOver)
                    Add(WorkEventKind.TakenOver, "took it over");
                else if (change.FromState == nameof(ReportedExecutionState.InProgress))
                    Add(WorkEventKind.Progress, "reported progress");
                else
                    Add(WorkEventKind.Started, "started on it");
                continue;
            }

            switch (change.Dimension, change.ToState)
            {
                // A check or an approval that stopped counting because the work was reopened.
                case (WorkItemTransitionDimension.Verification, nameof(WorkVerificationState.Unverified)):
                case (WorkItemTransitionDimension.Approval, nameof(WorkApprovalState.Pending)):
                    break;
                case (WorkItemTransitionDimension.Reported, nameof(ReportedExecutionState.Completed)):
                    Add(WorkEventKind.Finished, "reported it finished");
                    break;
                case (WorkItemTransitionDimension.Reported, nameof(ReportedExecutionState.Blocked)):
                    Add(WorkEventKind.Stuck, "got stuck");
                    break;
                case (WorkItemTransitionDimension.Reported, nameof(ReportedExecutionState.Failed)):
                    Add(WorkEventKind.Failed, "could not finish it");
                    break;
                case (WorkItemTransitionDimension.Reported, _) when change.FromState == nameof(ReportedExecutionState.NotStarted):
                    Add(WorkEventKind.OfferedAgain, "offered it to agents again");
                    break;
                case (WorkItemTransitionDimension.Reported, _):
                    // Cancelling work ends the claim on it. That is one thing somebody did, and it is told already.
                    if (i == 0 || ordered[i - 1] is not { Dimension: WorkItemTransitionDimension.Planned, ToState: nameof(PlannedWorkState.Cancelled) } cancelled ||
                        cancelled.ActorId != change.ActorId || cancelled.Reason != change.Reason)
                    {
                        var own = holder is null || holder == change.ActorId;
                        Add(own ? WorkEventKind.GivenBack : WorkEventKind.TakenAway, own ? "gave it back" : "took it away");
                    }
                    holder = null;
                    break;
                case (WorkItemTransitionDimension.Verification, _):
                    Add(WorkEventKind.Checked, "checked it");
                    break;
                case (WorkItemTransitionDimension.Approval, nameof(WorkApprovalState.Approved)):
                    Add(WorkEventKind.Approved, "approved it");
                    break;
                case (WorkItemTransitionDimension.Approval, _):
                    Add(WorkEventKind.NotAccepted, "did not accept it");
                    break;
                case (WorkItemTransitionDimension.Planned, nameof(PlannedWorkState.Cancelled)):
                    Add(WorkEventKind.Cancelled, "cancelled it");
                    break;
                case (WorkItemTransitionDimension.Details, _):
                    Add(WorkEventKind.Planned, change.ToState == "goes on" ? "decided that it goes on" : "changed its description");
                    break;
                default:
                    Add(WorkEventKind.Planned, $"changed the plan from {change.FromState} to {change.ToState}");
                    break;
            }
        }
        return events;
    }

    /// <summary>What somebody wrote, without the tool names and ids the system puts beside it.</summary>
    private static string? WithoutSystemWords(string reason)
    {
        var said = PreviousHolder().Replace(reason.Replace("Claimed through claim_next_ready_work_item.", "", StringComparison.Ordinal), "").Trim();
        return said.Length == 0 ? null : said;
    }

    [GeneratedRegex(@" ?\(previous holder [0-9a-fA-F-]{36}\)")]
    private static partial Regex PreviousHolder();
}
