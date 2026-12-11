using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Planning;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Coordination;

/// <summary>What a lock did: the campaigns that go on, and how much work goes on, reads its design again, and stops.</summary>
public sealed record PlanVersionOutcome(IReadOnlySet<CampaignId> Campaigns, int GoesOn, int ReadsAgain, int Stops);

/// <summary>
/// What a new plan version does to work that is going on. Work the change does not reach goes on as it is, on record, in its own
/// campaign and with its leases. The old version is never rewritten. <see cref="PreviewAsync"/> tells it before the lock,
/// <see cref="ApplyAsync"/> does it, and both ask <see cref="PlanChangeEffects"/>.
/// </summary>
public sealed class PlanVersionChange(
    ICoordinationRepository coordination,
    IKnowledgeRevisionRepository revisions,
    IKnowledgeItemRepository knowledge,
    IRelationshipRepository relationships,
    IWorkPlanningRepository work,
    IRequirementChangeSetRepository changeSets,
    IImpactAnalysisReportRepository reports,
    IPlanRebaseDecisionRepository decisions,
    ImpactAnalysisService impact,
    IPlanDesignRepository plans,
    IAuditRepository audit,
    ITransactionalOutbox outbox)
{
    public async Task<PlanInForce> ReadPlanAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default)
    {
        var versions = await coordination.ListBaselinesByProjectAsync(tenantId, projectId, ct);
        var current = versions.MaxBy(version => version.ExpectedPlanVersion);
        return new PlanInForce(current, versions, current is null ? [] : await decisions.ListGoingOnAsync(tenantId, projectId, ct));
    }

    /// <summary>What a minor and a major version would do, and which of the two fits the change. Nothing is stored.</summary>
    public async Task<PlanVersionAdvice> PreviewAsync(
        TenantId tenantId, ProjectId projectId, PlanBaseline? current, IReadOnlyCollection<Guid> approved, CancellationToken ct = default)
    {
        if (current is null)
            return new PlanVersionAdvice(nameof(PlanVersionKind.Major), "This is the first version of the plan.", [new(nameof(PlanVersionKind.Major), "1.0", [])]);

        var change = await CompareAsync(tenantId, projectId, current, approved, ct);
        var (suggested, why) = Suggest(change);
        var choices = new List<PlanVersionChoice>();
        foreach (var kind in new[] { PlanVersionKind.Minor, PlanVersionKind.Major })
        {
            var (major, minor) = current.Next(kind);
            choices.Add(new PlanVersionChoice(kind.ToString(), $"{major}.{minor}", change.EffectsOf(kind)
                .Select(finding => new WorkEffectView(finding.Work.Id.Value, finding.Work.Objective, finding.Effect.ToString(), change.Why(finding))).ToList()));
        }

        return new PlanVersionAdvice(suggested.ToString(), why, choices);
    }

    /// <summary>Records what happens to the work of the version before.</summary>
    public async Task<PlanVersionOutcome> ApplyAsync(
        TenantId tenantId, ProjectId projectId, PrincipalId actor, PlanBaseline successor, PlanBaseline predecessor, PlanVersionKind kind, CancellationToken ct = default)
    {
        var change = await CompareAsync(tenantId, projectId, predecessor, successor.ApprovedRevisionIds, ct);
        var changeSet = RequirementChangeSet.Create(tenantId, projectId, actor, change.Describe(actor, successor), $"plan-lock:{successor.Id.Value:N}");
        var report = await impact.AnalyzeAsync(changeSet, actor, ct);
        await changeSets.AddAsync(changeSet, ct);
        await reports.AddAsync(report, ct);

        await ReopenFinishedWorkAsync(tenantId, projectId, actor, change.Items, successor, ct);
        if (kind == PlanVersionKind.Minor)
            await FollowChangedRequirementsAsync(tenantId, projectId, actor, change, successor, ct);

        var effects = change.EffectsOf(kind);
        var goingOn = effects.Where(finding => finding.Effect is WorkEffect.GoesOn or WorkEffect.GoesOnAndChecks).ToList();
        foreach (var finding in goingOn)
        {
            var asksToCheck = finding.Effect == WorkEffect.GoesOnAndChecks;
            await decisions.AddAsync(PlanRebaseDecision.LetGoOn(
                tenantId, projectId, finding.Work.Id, report.Id, successor, actor, $"Version {successor.Label}: {change.Why(finding)}", asksToCheck), ct);
            if (asksToCheck)
                await TellAsync(tenantId, projectId, actor, "plan.work.check", finding.Work, null, successor, change.Why(finding), ct);
        }

        foreach (var group in effects.Where(finding => finding.Effect == WorkEffect.ReadsAgain).GroupBy(finding => finding.Work.CampaignId))
            await ContinueAfterReadingAsync(tenantId, projectId, actor, report.Id, group.Key, [.. group], change, successor, ct);

        return new PlanVersionOutcome(
            goingOn.Select(finding => finding.Work.CampaignId).ToHashSet(),
            goingOn.Count,
            effects.Count(finding => finding.Effect == WorkEffect.ReadsAgain),
            effects.Count(finding => finding.Effect == WorkEffect.Stops));
    }

    private async Task<Comparison> CompareAsync(
        TenantId tenantId, ProjectId projectId, PlanBaseline before, IReadOnlyCollection<Guid> after, CancellationToken ct)
    {
        var itemOf = new Dictionary<Guid, Guid>();
        async Task LearnAsync(IEnumerable<Guid> ids, bool required)
        {
            foreach (var id in ids.Where(id => !itemOf.ContainsKey(id)).Distinct().ToArray())
            {
                if (await revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(id), ct) is { } revision)
                    itemOf[id] = revision.KnowledgeItemId.Value;
                else if (required)
                    throw new NotFoundException($"Locked revision '{id}' was not found.");
            }
        }

        var removed = before.ApprovedRevisionIds.Except(after).ToArray();
        var added = after.Except(before.ApprovedRevisionIds).ToArray();
        await LearnAsync([.. removed, .. added], required: true);
        var addedByItem = added.ToDictionary(id => itemOf[id]);
        var replaced = removed.Where(id => addedByItem.ContainsKey(itemOf[id])).ToDictionary(id => id, id => addedByItem[itemOf[id]]);
        var changedItems = replaced.Keys.Select(id => itemOf[id]).ToHashSet();
        var items = new PlanItemChanges(
            changedItems,
            removed.Where(id => !replaced.ContainsKey(id)).Select(id => itemOf[id]).ToHashSet(),
            addedByItem.Keys.Where(item => !changedItems.Contains(item)).ToHashSet());

        // Only work that could go on until now is looked at. What an earlier version stopped still waits for its decision.
        var plan = await ReadPlanAsync(tenantId, projectId, ct);
        var goingOn = (await coordination.ListWorkPackagesByProjectAsync(tenantId, projectId, ct)).Where(package => package.IsOpen && plan.Holds(package)).ToList();
        await LearnAsync(goingOn.SelectMany(package => package.ScopeRevisionIds), required: false);

        var known = new Dictionary<Guid, KnowledgeItem>();
        foreach (var id in items.Changed.Concat(items.Withdrawn).Concat(items.Added))
        {
            if (await knowledge.GetByIdAsync(tenantId, new KnowledgeItemId(id), ct) is { } item)
                known[id] = item;
        }

        return new Comparison(
            items,
            removed,
            added,
            replaced,
            goingOn,
            itemOf,
            (await plans.ListLinksAsync(tenantId, projectId, ct)).ToLookup(link => link.WorkItemId.Value, link => link.KnowledgeItemId.Value),
            known,
            (await relationships.ListByProjectAsync(tenantId, projectId, ct))
                .Select(edge => (edge.SourceItemId.Value, edge.TargetItemId.Value, edge.RelationTypeCode, edge.Status == RelationshipStatus.Active)).ToList(),
            (await work.ListDependenciesAsync(tenantId, projectId, ct)).ToList());
    }

    /// <summary>A new direction is a goal, a limit or the architecture that changed, a new limit, or something that is gone.</summary>
    private static (PlanVersionKind Kind, string Why) Suggest(Comparison change)
    {
        if (!change.Items.Any)
            return (PlanVersionKind.Minor, "Nothing in the plan changed since the last version.");
        if (change.Items.Withdrawn.Count > 0)
            return (PlanVersionKind.Major, $"{change.Names(change.Items.Withdrawn)} {(change.Items.Withdrawn.Count == 1 ? "is" : "are")} no longer in the plan.");
        if (change.Items.Changed.Where(change.IsDirection).ToArray() is { Length: > 0 } direction)
            return (PlanVersionKind.Major, $"{change.Names(direction)} changed, and that is about a goal, a limit or the architecture.");
        if (change.Items.Added.Where(change.IsLimit).ToArray() is { Length: > 0 } limits)
            return (PlanVersionKind.Major, $"{change.Names(limits)} {(limits.Length == 1 ? "is a new limit" : "are new limits")} for what is built.");
        return change.Items.Changed.Count == 0
            ? (PlanVersionKind.Minor, $"It only adds to the plan: {change.Names(change.Items.Added)}.")
            : (PlanVersionKind.Minor, "It changes or adds details. No goal, limit or architecture changed, and nothing was taken out.");
    }

    /// <summary>Work whose requirement changed goes on as a new package that builds the new text, with the same files in hand.</summary>
    private async Task ContinueAfterReadingAsync(
        TenantId tenantId, ProjectId projectId, PrincipalId actor, ImpactAnalysisReportId reportId, CampaignId from,
        IReadOnlyList<WorkEffectFinding> findings, Comparison change, PlanBaseline successor, CancellationToken ct)
    {
        var origin = await coordination.GetCampaignByIdAsync(tenantId, from, ct) ?? throw new NotFoundException("Campaign not found.");
        var campaign = ExecutionCampaign.Create(tenantId, projectId, successor.Id.Value, $"{Shorten(origin.Objective, 400)} (plan {successor.Label})", origin.ExecutionMode);
        // What somebody stopped by hand stays stopped, and a lock does not start what was not started yet.
        if (origin.Status != CampaignStatus.Proposed)
            campaign.Activate();
        if (origin.Status == CampaignStatus.Suspended)
            campaign.Suspend();
        await coordination.AddCampaignAsync(campaign, ct);
        var pins = (await coordination.ListPinsByCampaignsAsync(tenantId, [from], ct)).Select(pin => pin.CopyOnto(campaign.Id)).ToArray();
        if (pins.Length > 0)
            await coordination.AddCampaignPinsAsync(pins, ct);

        foreach (var finding in findings)
        {
            var package = finding.Work;
            var continuation = WorkPackage.CreateContinuation(package, successor.Id.Value, ContinuationKey(package.Key, successor), campaign.Id, change.Replaced);
            await coordination.AddWorkPackageAsync(continuation, ct);
            var decision = PlanRebaseDecision.Authorize(
                tenantId, projectId, package.Id, reportId, PlanRebaseDecisionKind.ContinueAfterContextRefresh, actor, $"Version {successor.Label}: {change.Why(finding)}");
            decision.AttachContinuation(continuation.Id);
            await decisions.AddAsync(decision, ct);
            await LeaseHandoff.MoveActiveAsync(coordination, package, continuation, ct);
            await TellAsync(tenantId, projectId, actor, "plan.work.read_again", package, continuation, successor, change.Why(finding), ct);
            package.Cancel();
        }
    }

    private Task TellAsync(
        TenantId tenantId, ProjectId projectId, PrincipalId actor, string type, WorkPackage package, WorkPackage? continuation, PlanBaseline successor, string why, CancellationToken ct) =>
        outbox.EnqueueAsync(
            new AuthorizedScope(tenantId, actor, projectId, type, package.Id.Value.ToString("N")),
            type,
            "1.0",
            JsonSerializer.Serialize(new
            {
                version = successor.Label,
                planVersion = successor.ExpectedPlanVersion,
                workPackageId = package.Id.Value,
                continuationWorkPackageId = continuation?.Id.Value,
                why,
            }),
            ct);

    /// <summary>
    /// In a minor version the work that is not finished builds the new text of a changed requirement, so its link moves along. In a
    /// major one a person says so for each.
    /// </summary>
    private async Task FollowChangedRequirementsAsync(
        TenantId tenantId, ProjectId projectId, PrincipalId actor, Comparison change, PlanBaseline successor, CancellationToken ct)
    {
        var links = await plans.ListLinksAsync(tenantId, projectId, ct);
        foreach (var link in links.Where(link => change.Replaced.ContainsKey(link.RevisionId.Value)))
        {
            var item = await work.GetWorkItemAsync(tenantId, projectId, link.WorkItemId, ct);
            if (item is null || item.ReportedState == ReportedExecutionState.Completed || item.PlannedState == PlannedWorkState.Cancelled)
                continue;

            var newest = new KnowledgeRevisionId(change.Replaced[link.RevisionId.Value]);
            await plans.RemoveLinkAsync(link, ct);
            // A person may have linked the new text already.
            if (links.Any(other => other.WorkItemId == link.WorkItemId && other.RevisionId == newest))
                continue;
            var moved = PlanWorkLink.Create(tenantId, projectId, link.WorkItemId, link.KnowledgeItemId, newest, actor);
            await plans.AddLinkAsync(moved, ct);
            await audit.AddAsync(AuditRecord.Record(tenantId, actor, "plan.work-link.repinned", "PlanWorkLink", moved.Id.Value.ToString(),
                JsonSerializer.Serialize(new
                {
                    projectId = projectId.Value,
                    workItemId = link.WorkItemId.Value,
                    knowledgeItemId = link.KnowledgeItemId.Value,
                    revisionId = newest.Value,
                    replacedRevisionIds = new[] { link.RevisionId.Value },
                    reason = $"Plan version {successor.Label}",
                }), correlationId: null), ct);
        }
    }

    private async Task ReopenFinishedWorkAsync(
        TenantId tenantId, ProjectId projectId, PrincipalId actor, PlanItemChanges changes, PlanBaseline successor, CancellationToken ct)
    {
        var reason = $"Plan version {successor.Label} replaced knowledge this work was checked against. Check it again.";
        var reached = (await plans.ListLinksAsync(tenantId, projectId, ct))
            .Where(link => changes.Changed.Contains(link.KnowledgeItemId.Value) || changes.Withdrawn.Contains(link.KnowledgeItemId.Value))
            .Select(link => link.WorkItemId)
            .Distinct();
        foreach (var id in reached)
        {
            if (await work.GetWorkItemAsync(tenantId, projectId, id, ct) is { } item &&
                (item.VerificationState == WorkVerificationState.Verified || item.ApprovalState == WorkApprovalState.Approved))
                await work.AddTransitionsAsync(item.RequireReverification(actor, reason, item.Version), ct);
        }
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length];

    private static string ContinuationKey(string predecessorKey, PlanBaseline successor)
    {
        var suffix = $".v{successor.Label}.{Guid.NewGuid().ToString("N")[..6]}";
        return Shorten(predecessorKey, 100 - suffix.Length) + suffix;
    }

    /// <summary>What differs between two versions, and the work it may reach.</summary>
    private sealed record Comparison(
        PlanItemChanges Items,
        IReadOnlyList<Guid> Removed,
        IReadOnlyList<Guid> Added,
        IReadOnlyDictionary<Guid, Guid> Replaced,
        IReadOnlyList<WorkPackage> GoingOn,
        IReadOnlyDictionary<Guid, Guid> ItemOf,
        ILookup<Guid, Guid> Links,
        IReadOnlyDictionary<Guid, KnowledgeItem> Known,
        IReadOnlyList<(Guid Source, Guid Target, string Code, bool Active)> Relations,
        IReadOnlyList<WorkItemDependency> Dependencies)
    {
        public IReadOnlyList<WorkEffectFinding> EffectsOf(PlanVersionKind kind) =>
            Items.Any
                ? PlanChangeEffects.Of(kind, GoingOn, Builds, Items, Relations, Dependencies)
                : GoingOn.Select(package => new WorkEffectFinding(package, WorkEffect.GoesOn, WorkEffectCause.NothingChanged, [])).ToList();

        /// <summary>The items a package names itself, and the ones its work items are linked to.</summary>
        private HashSet<Guid> Builds(WorkPackage package) =>
        [
            .. package.ScopeRevisionIds.Where(ItemOf.ContainsKey).Select(id => ItemOf[id]),
            .. package.ScopeWorkItemIds.SelectMany(id => Links[id]),
        ];

        public bool IsLimit(Guid item) => TypeOf(item) is "requirements.constraint" or "plan.constraint";

        public bool IsDirection(Guid item) =>
            IsLimit(item) || TypeOf(item) is "strategy.goal" or "plan.goal" || TypeOf(item).StartsWith("architecture.", StringComparison.Ordinal);

        private string TypeOf(Guid item) => Known.TryGetValue(item, out var known) ? known.TypeId : string.Empty;

        public string Names(IEnumerable<Guid> items)
        {
            const int shown = 3;
            var keys = items.Select(item => Known.TryGetValue(item, out var known) ? known.Key : "an item").OrderBy(key => key, StringComparer.Ordinal).ToList();
            return keys.Count <= shown ? string.Join(", ", keys) : $"{string.Join(", ", keys.Take(shown))} and {keys.Count - shown} more";
        }

        public string Why(WorkEffectFinding finding) => finding.Cause switch
        {
            WorkEffectCause.Changed => $"{Names(finding.Items)} changed, and this work builds it.",
            WorkEffectCause.NoLongerInPlan => $"{Names(finding.Items)} is no longer in the plan, and this work builds it.",
            WorkEffectCause.DependsOnChange => $"This work depends on {Names(finding.Items)}, which changed.",
            WorkEffectCause.NamesNothing => "This work does not say what it builds, so DevWeave cannot tell whether the change reaches it.",
            WorkEffectCause.WaitsForStoppedWork => "This work waits for other work that stops.",
            _ => "Nothing this work builds or depends on changed.",
        };

        public List<RequirementChangeDescriptor> Describe(PrincipalId actor, PlanBaseline successor)
        {
            RequirementChangeDescriptor One(RequirementChangeKind kind, Guid[] previous, Guid[] result, Guid key) => new(
                kind,
                previous.Select(id => new KnowledgeRevisionId(id)).ToArray(),
                result.Select(id => new KnowledgeRevisionId(id)).ToArray(),
                actor,
                $"Locked plan version {successor.Label}.",
                successor.CreatedAt,
                $"plan-lock:{successor.Id.Value:N}:{kind}:{key:N}");

            return
            [
                .. Removed.Select(id => Replaced.TryGetValue(id, out var next)
                    ? One(RequirementChangeKind.Replaced, [id], [next], id)
                    : One(RequirementChangeKind.Withdrawn, [id], [], id)),
                .. Added.Where(id => !Replaced.Values.Contains(id)).Select(id => One(RequirementChangeKind.Added, [], [id], id)),
            ];
        }
    }
}
