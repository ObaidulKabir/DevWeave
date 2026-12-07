using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Planning;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Coordination;

/// <summary>
/// After a new plan version has suspended older campaigns, continues the packages whose
/// knowledge is unchanged. The locking owner is the authorizer. Affected packages stay on
/// the suspended campaign. The old baseline is not rewritten.
/// </summary>
public sealed class ContinueUnaffectedWork
{
    private readonly ICoordinationRepository _coordination;
    private readonly IKnowledgeRevisionRepository _revisions;
    private readonly IRelationshipRepository _relationships;
    private readonly IWorkPlanningRepository _work;
    private readonly IRequirementChangeSetRepository _changeSets;
    private readonly IImpactAnalysisReportRepository _reports;
    private readonly IPlanRebaseDecisionRepository _decisions;
    private readonly ImpactAnalysisService _impact;
    private readonly IPlanDesignRepository _plans;
    private readonly ITransactionalOutbox _outbox;

    public ContinueUnaffectedWork(
        ICoordinationRepository coordination,
        IKnowledgeRevisionRepository revisions,
        IRelationshipRepository relationships,
        IWorkPlanningRepository work,
        IRequirementChangeSetRepository changeSets,
        IImpactAnalysisReportRepository reports,
        IPlanRebaseDecisionRepository decisions,
        ImpactAnalysisService impact,
        IPlanDesignRepository plans,
        ITransactionalOutbox outbox)
    {
        _coordination = coordination;
        _revisions = revisions;
        _relationships = relationships;
        _work = work;
        _changeSets = changeSets;
        _reports = reports;
        _decisions = decisions;
        _impact = impact;
        _plans = plans;
        _outbox = outbox;
    }

    public async Task<int> ApplyAsync(
        TenantId tenantId,
        ProjectId projectId,
        PrincipalId actor,
        PlanBaseline successor,
        PlanBaseline predecessor,
        CancellationToken ct = default)
    {
        var previous = predecessor.ApprovedRevisionIds.ToHashSet();
        var current = successor.ApprovedRevisionIds.ToHashSet();
        var removed = previous.Where(id => !current.Contains(id)).ToArray();
        var added = current.Where(id => !previous.Contains(id)).ToArray();
        if (removed.Length == 0 && added.Length == 0)
            return 0;

        var revisionItems = new Dictionary<Guid, Guid>();
        var changes = new List<RequirementChangeDescriptor>();
        foreach (var revisionId in removed)
        {
            var revision = await _revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(revisionId), ct)
                ?? throw new NotFoundException($"Locked revision '{revisionId}' was not found.");
            revisionItems[revisionId] = revision.KnowledgeItemId.Value;
            var replacement = await ReplacementForAsync(tenantId, revision.KnowledgeItemId, added, revisionItems, ct);
            changes.Add(replacement is null
                ? Change(RequirementChangeKind.Withdrawn, [revisionId], [], actor, successor, revisionId)
                : Change(RequirementChangeKind.Replaced, [revisionId], [replacement.Value], actor, successor, revisionId));
        }

        foreach (var revisionId in added.Where(id => changes.All(change => !change.ResultRevisions.Any(result => result.Value == id))))
        {
            var revision = await _revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(revisionId), ct)
                ?? throw new NotFoundException($"Locked revision '{revisionId}' was not found.");
            revisionItems[revisionId] = revision.KnowledgeItemId.Value;
            changes.Add(Change(RequirementChangeKind.Added, [], [revisionId], actor, successor, revisionId));
        }

        var changeSet = RequirementChangeSet.Create(
            tenantId,
            projectId,
            actor,
            changes,
            $"plan-lock:{successor.Id.Value:N}");
        var report = await _impact.AnalyzeAsync(changeSet, actor, ct);
        await _changeSets.AddAsync(changeSet, ct);
        await _reports.AddAsync(report, ct);

        var packages = await _coordination.ListWorkPackagesByProjectAsync(tenantId, projectId, ct);
        var scopeIds = packages.SelectMany(package => package.ScopeRevisionIds).Distinct().ToArray();
        foreach (var revisionId in scopeIds.Where(id => !revisionItems.ContainsKey(id)))
        {
            var revision = await _revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(revisionId), ct);
            if (revision is not null)
                revisionItems[revisionId] = revision.KnowledgeItemId.Value;
        }

        var seedItems = removed.Concat(added)
            .Where(revisionItems.ContainsKey)
            .Select(id => revisionItems[id])
            .ToHashSet();
        var edges = (await _relationships.ListByProjectAsync(tenantId, projectId, ct))
            .Select(edge => (
                edge.SourceItemId.Value,
                edge.TargetItemId.Value,
                edge.RelationTypeCode,
                edge.Status == RelationshipStatus.Active));
        var closure = UnaffectedWorkSelection.ItemClosure(seedItems, edges);

        var open = packages.Where(package => package.IsOpen).ToList();
        var survivors = open
            .Where(package => UnaffectedWorkSelection.ScopeSurvives(package, successor.Id.Value, current, closure, revisionItems))
            .ToList();
        var stopped = open.Except(survivors).ToList();
        var dependencies = await _work.ListDependenciesAsync(tenantId, projectId, ct);
        survivors = UnaffectedWorkSelection.WithoutWorkWaitingOn(survivors, stopped, dependencies.ToList());
        await ReopenFinishedWorkAsync(tenantId, projectId, actor, seedItems, successor.ExpectedPlanVersion, ct);
        if (survivors.Count == 0)
            return 0;

        var campaign = ExecutionCampaign.Create(
            tenantId,
            projectId,
            successor.Id.Value,
            $"Continue unchanged work on plan version {successor.ExpectedPlanVersion}",
            "Mediated");
        campaign.Activate();
        await _coordination.AddCampaignAsync(campaign, ct);

        var pins = await _coordination.ListPinsByCampaignsAsync(
            tenantId,
            survivors.Select(package => package.CampaignId).Distinct().ToArray(),
            ct);
        var copied = pins
            .GroupBy(pin => pin.TargetId)
            .Select(group => group.First().CopyOnto(campaign.Id))
            .ToArray();
        if (copied.Length > 0)
            await _coordination.AddCampaignPinsAsync(copied, ct);

        foreach (var package in survivors)
        {
            var key = ContinuationKey(package.Key, successor.ExpectedPlanVersion);
            var continuation = WorkPackage.CreateContinuation(package, successor.Id.Value, key, campaign.Id);
            await _coordination.AddWorkPackageAsync(continuation, ct);

            var decision = PlanRebaseDecision.Authorize(
                tenantId,
                projectId,
                package.Id,
                report.Id,
                PlanRebaseDecisionKind.ContinueUnchanged,
                actor,
                $"Plan version {successor.ExpectedPlanVersion} still contains every revision this package implements, and none of those items is in the impact closure of the lock.");
            decision.AttachContinuation(continuation.Id);
            await _decisions.AddAsync(decision, ct);
            await LeaseHandoff.MoveActiveAsync(_coordination, package, continuation, ct);
            await _outbox.EnqueueAsync(
                new AuthorizedScope(
                    tenantId,
                    actor,
                    projectId,
                    "plan.work.continued",
                    continuation.Id.Value.ToString("N")),
                "plan.work.continued",
                "1.0",
                JsonSerializer.Serialize(new
                {
                    planVersion = successor.ExpectedPlanVersion,
                    workPackageId = package.Id.Value,
                    continuationWorkPackageId = continuation.Id.Value,
                    campaignId = campaign.Id.Value,
                    instruction = "The same revisions continue on the new work package. Take a lease there. Do not redesign them.",
                }),
                ct);
            package.Cancel();
        }

        return survivors.Count;
    }

    private async Task ReopenFinishedWorkAsync(
        TenantId tenantId,
        ProjectId projectId,
        PrincipalId actor,
        IReadOnlySet<Guid> changedItemIds,
        int planVersion,
        CancellationToken ct)
    {
        if (changedItemIds.Count == 0)
            return;

        var reason = $"Plan version {planVersion} replaced knowledge this work was checked against. Check it again.";
        var seen = new HashSet<Guid>();
        var pins = (await _plans.ListLinksAsync(tenantId, projectId, ct))
            .GroupBy(link => (link.WorkItemId, link.KnowledgeItemId))
            .Select(group => group.OrderByDescending(link => link.CreatedAt).First());
        foreach (var pin in pins)
        {
            if (!changedItemIds.Contains(pin.KnowledgeItemId.Value) || !seen.Add(pin.WorkItemId.Value))
                continue;

            var item = await _work.GetWorkItemAsync(tenantId, projectId, pin.WorkItemId, ct);
            if (item is null)
                continue;
            if (item.VerificationState != WorkVerificationState.Verified &&
                item.ApprovalState != WorkApprovalState.Approved)
                continue;

            var transitions = item.RequireReverification(actor, reason, item.Version);
            await _work.AddTransitionsAsync(transitions, ct);
        }
    }

    private async Task<Guid?> ReplacementForAsync(
        TenantId tenantId,
        KnowledgeItemId itemId,
        IReadOnlyList<Guid> added,
        Dictionary<Guid, Guid> revisionItems,
        CancellationToken ct)
    {
        foreach (var revisionId in added)
        {
            if (!revisionItems.TryGetValue(revisionId, out var known))
            {
                var revision = await _revisions.GetByIdAsync(tenantId, new KnowledgeRevisionId(revisionId), ct);
                if (revision is null)
                    continue;
                known = revision.KnowledgeItemId.Value;
                revisionItems[revisionId] = known;
            }

            if (known == itemId.Value)
                return revisionId;
        }

        return null;
    }

    private static RequirementChangeDescriptor Change(
        RequirementChangeKind kind,
        Guid[] previous,
        Guid[] result,
        PrincipalId actor,
        PlanBaseline successor,
        Guid key)
    {
        return new RequirementChangeDescriptor(
            kind,
            previous.Select(id => new KnowledgeRevisionId(id)).ToArray(),
            result.Select(id => new KnowledgeRevisionId(id)).ToArray(),
            actor,
            $"Locked plan version {successor.ExpectedPlanVersion}.",
            successor.CreatedAt,
            $"plan-lock:{successor.Id.Value:N}:{kind}:{key:N}");
    }

    private static string ContinuationKey(string predecessorKey, int planVersion)
    {
        var suffix = $".v{planVersion}.{Guid.NewGuid():N}"[..12];
        var room = 100 - suffix.Length;
        var stem = predecessorKey.Length <= room ? predecessorKey : predecessorKey[..room];
        return stem + suffix;
    }
}
