using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Coordination;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Planning;

/// <summary>
/// Records an Owner/Admin rebase decision for one work package against an impact report.
/// A continuation is a new package on a new campaign at the latest plan version. The old
/// campaign stays suspended, so other packages on it do not start running again.
/// </summary>
public sealed class AuthorizePlanRebaseDecision
{
    private readonly IImpactAnalysisReportRepository _reports;
    private readonly IPlanRebaseDecisionRepository _decisions;
    private readonly ICoordinationRepository _coordination;
    private readonly ITransactionalOutbox _outbox;
    private readonly IProjectMembershipRepository _memberships;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IContentInspector? _inspector;
    private readonly IAuditRepository? _audit;
    private readonly IKnowledgeRevisionRepository? _revisions;

    public AuthorizePlanRebaseDecision(
        IImpactAnalysisReportRepository reports,
        IPlanRebaseDecisionRepository decisions,
        ICoordinationRepository coordination,
        ITransactionalOutbox outbox,
        IProjectMembershipRepository memberships,
        IUnitOfWork unitOfWork,
        IContentInspector? inspector = null,
        IAuditRepository? audit = null,
        IKnowledgeRevisionRepository? revisions = null)
    {
        _reports = reports;
        _decisions = decisions;
        _coordination = coordination;
        _outbox = outbox;
        _memberships = memberships;
        _unitOfWork = unitOfWork;
        _inspector = inspector;
        _audit = audit;
        _revisions = revisions;
    }

    /// <summary>What replaced the revisions the work was made for, so that it goes on with the text of the current plan.</summary>
    private async Task<Dictionary<Guid, Guid>> NewestRevisionsAsync(WorkPackage package, PlanBaseline current, CancellationToken ct)
    {
        var newest = new Dictionary<Guid, Guid>();
        var outdated = package.ScopeRevisionIds.Except(current.ApprovedRevisionIds).ToArray();
        if (_revisions is null || outdated.Length == 0)
            return newest;

        var byItem = new Dictionary<KnowledgeItemId, Guid>();
        foreach (var id in current.ApprovedRevisionIds)
        {
            if (await _revisions.GetByIdAsync(package.TenantId, new KnowledgeRevisionId(id), ct) is { } revision)
                byItem[revision.KnowledgeItemId] = id;
        }

        foreach (var id in outdated)
        {
            if (await _revisions.GetByIdAsync(package.TenantId, new KnowledgeRevisionId(id), ct) is { } revision && byItem.TryGetValue(revision.KnowledgeItemId, out var next))
                newest[id] = next;
        }

        return newest;
    }

    public async Task<PlanRebaseDecision> ExecuteAsync(
        TenantId tenantId,
        ProjectId projectId,
        ImpactAnalysisReportId impactReportId,
        WorkPackageId workPackageId,
        PlanRebaseDecisionKind kind,
        PrincipalId authorizedBy,
        string reason,
        CancellationToken ct = default)
    {
        var report = await _reports.GetByIdAsync(tenantId, impactReportId, ct)
            ?? throw new NotFoundException($"Impact analysis report '{impactReportId}' was not found.");
        if (report.ProjectId != projectId)
            throw new NotFoundException($"Impact analysis report '{impactReportId}' was not found.");

        await ProjectWorkAuthorization.EnsureMemberAsync(
            _memberships, tenantId, report.ProjectId, authorizedBy, reviewerOnly: true, ct);

        var package = await _coordination.GetWorkPackageByIdAsync(tenantId, workPackageId, ct)
            ?? throw new NotFoundException($"Work package '{workPackageId}' was not found.");
        if (package.ProjectId != report.ProjectId)
            throw new NotFoundException($"Work package '{workPackageId}' was not found within this project.");

        if (_inspector is not null && await _inspector.InspectAsync(string.Empty, "text/plain", System.Text.Encoding.UTF8.GetBytes(reason ?? string.Empty), ct)
                is { Verdict: not ContentVerdict.Allow } refused)
            throw new ArgumentException($"The content policy does not allow this reason. {string.Join(" ", refused.Reasons)}");

        if (package.IsUnscoped && kind is PlanRebaseDecisionKind.ContinueUnchanged
                or PlanRebaseDecisionKind.ContinueAfterContextRefresh)
        {
            throw new ConflictException(
                "Unscoped work packages cannot continue without an explicit replan or supersede decision.");
        }

        var decision = PlanRebaseDecision.Authorize(
            tenantId,
            report.ProjectId,
            workPackageId,
            impactReportId,
            kind,
            authorizedBy,
            reason!);

        if (decision.CreatesContinuation)
        {
            var baselines = await _coordination.ListBaselinesByProjectAsync(tenantId, projectId, ct);
            var latestBaseline = baselines.OrderByDescending(baseline => baseline.ExpectedPlanVersion).FirstOrDefault()
                ?? throw new ConflictException("A continuation package requires a locked plan baseline.");

            var campaign = ExecutionCampaign.Create(
                tenantId,
                projectId,
                latestBaseline.Id.Value,
                $"Continue {package.Key} on plan version {latestBaseline.Label}",
                "Mediated");
            campaign.Activate();
            await _coordination.AddCampaignAsync(campaign, ct);

            var pins = await _coordination.ListPinsByCampaignsAsync(tenantId, [package.CampaignId], ct);
            var copied = pins
                .GroupBy(pin => pin.TargetId)
                .Select(group => group.First().CopyOnto(campaign.Id))
                .ToArray();
            if (copied.Length > 0)
                await _coordination.AddCampaignPinsAsync(copied, ct);

            var continuationKey = $"{package.Key}.cont.{decision.Id.Value:N}"[..Math.Min(
                100,
                $"{package.Key}.cont.{decision.Id.Value:N}".Length)];
            var continuation = WorkPackage.CreateContinuation(
                package, latestBaseline.Id.Value, continuationKey, campaign.Id, await NewestRevisionsAsync(package, latestBaseline, ct));
            await _coordination.AddWorkPackageAsync(continuation, ct);
            decision.AttachContinuation(continuation.Id);

            if (package.IsOpen)
            {
                await LeaseHandoff.MoveActiveAsync(_coordination, package, continuation, ct);
                package.Cancel();
            }
        }
        else if (kind is PlanRebaseDecisionKind.Cancel && package.IsOpen)
        {
            // Dropped work is closed, so that nobody is asked about it again and no agent can take it.
            foreach (var lease in (await _coordination.ListLeasesByWorkPackageAsync(tenantId, package.Id, ct)).Where(lease => lease.Status == LeaseStatus.Active))
                lease.Revoke();
            package.Cancel();
        }

        await _decisions.AddAsync(decision, ct);
        if (_audit is not null)
            await _audit.AddAsync(AuditRecord.Record(tenantId, authorizedBy, "work.stopped.decided", "WorkPackage", package.Id.Value.ToString(),
                JsonSerializer.Serialize(new { projectId = projectId.Value, subject = package.Objective, kind = kind.ToString(), reason = decision.Reason })), ct);

        await _outbox.EnqueueAsync(
            new AuthorizedScope(
                tenantId,
                authorizedBy,
                projectId,
                "plan.rebase.authorized",
                decision.Id.Value.ToString("N")),
            "plan.rebase.authorized",
            "1.0",
            JsonSerializer.Serialize(new
            {
                decisionId = decision.Id.Value,
                impactReportId = report.Id.Value,
                workPackageId = package.Id.Value,
                continuationWorkPackageId = decision.ContinuationWorkPackageId?.Value,
                kind = decision.Kind.ToString(),
                requiresContextRefresh = decision.RequiresContextRefresh,
            }),
            ct);

        await _unitOfWork.SaveChangesAsync(ct);
        return decision;
    }
}
