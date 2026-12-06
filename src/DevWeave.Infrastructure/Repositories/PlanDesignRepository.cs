using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

internal sealed class PlanDesignRepository(DevWeaveDbContext db) : IPlanDesignRepository
{
    public Task<PlanOutlineNode?> GetNodeAsync(TenantId tenant, ProjectId project, KnowledgeItemId item, CancellationToken ct) =>
        db.PlanOutlineNodes.SingleOrDefaultAsync(n => n.TenantId == tenant && n.ProjectId == project && n.ItemId == item, ct);

    public async Task<IReadOnlyList<PlanOutlineNode>> ListNodesAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
        await db.PlanOutlineNodes.AsNoTracking().Where(n => n.TenantId == tenant && n.ProjectId == project)
            .OrderBy(n => n.Position).ThenBy(n => n.CreatedAt).ToListAsync(ct);

    public Task AddNodeAsync(PlanOutlineNode node, CancellationToken ct)
    {
        db.PlanOutlineNodes.Add(node);
        return Task.CompletedTask;
    }

    public Task RemoveNodeAsync(PlanOutlineNode node, CancellationToken ct)
    {
        db.PlanOutlineNodes.Remove(node);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<PlanWorkLink>> ListLinksAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
        await db.PlanWorkLinks.AsNoTracking().Where(l => l.TenantId == tenant && l.ProjectId == project)
            .OrderBy(l => l.CreatedAt).ToListAsync(ct);

    public Task AddLinkAsync(PlanWorkLink link, CancellationToken ct)
    {
        db.PlanWorkLinks.Add(link);
        return Task.CompletedTask;
    }

    public async Task RemoveLinkAsync(PlanWorkLink link, CancellationToken ct)
    {
        // The caller typically holds a no-tracking instance (from ListLinksAsync); FindAsync checks the
        // local change tracker first, so this never conflicts with an instance already tracked in this
        // unit of work and still removes the right row when none is tracked yet.
        var tracked = await db.PlanWorkLinks.FindAsync([link.Id], ct) ?? link;
        db.PlanWorkLinks.Remove(tracked);
    }

    public Task<PlanExpansionProposal?> GetProposalAsync(TenantId tenant, ProjectId project, PlanExpansionProposalId id, CancellationToken ct) =>
        db.PlanExpansionProposals.SingleOrDefaultAsync(p => p.TenantId == tenant && p.ProjectId == project && p.Id == id, ct);

    public async Task<IReadOnlyList<PlanExpansionProposal>> ListProposalsAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
        await db.PlanExpansionProposals.AsNoTracking().Where(p => p.TenantId == tenant && p.ProjectId == project)
            .OrderBy(p => p.ProposedAt).ToListAsync(ct);

    public Task AddProposalAsync(PlanExpansionProposal proposal, CancellationToken ct)
    {
        db.PlanExpansionProposals.Add(proposal);
        return Task.CompletedTask;
    }

    public Task<WorkItemProposal?> GetWorkProposalAsync(TenantId tenant, ProjectId project, WorkItemProposalId id, CancellationToken ct) =>
        db.WorkItemProposals.SingleOrDefaultAsync(p => p.TenantId == tenant && p.ProjectId == project && p.Id == id, ct);

    public async Task<IReadOnlyList<WorkItemProposal>> ListWorkProposalsAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
        await db.WorkItemProposals.AsNoTracking().Where(p => p.TenantId == tenant && p.ProjectId == project)
            .OrderBy(p => p.ProposedAt).ToListAsync(ct);

    public Task AddWorkProposalAsync(WorkItemProposal proposal, CancellationToken ct)
    {
        db.WorkItemProposals.Add(proposal);
        return Task.CompletedTask;
    }

    public Task<RelationProposal?> GetRelationProposalAsync(TenantId tenant, ProjectId project, RelationProposalId id, CancellationToken ct) =>
        db.RelationProposals.SingleOrDefaultAsync(p => p.TenantId == tenant && p.ProjectId == project && p.Id == id, ct);

    public async Task<IReadOnlyList<RelationProposal>> ListRelationProposalsAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
        await db.RelationProposals.AsNoTracking().Where(p => p.TenantId == tenant && p.ProjectId == project)
            .OrderBy(p => p.ProposedAt).ToListAsync(ct);

    public Task AddRelationProposalAsync(RelationProposal proposal, CancellationToken ct)
    {
        db.RelationProposals.Add(proposal);
        return Task.CompletedTask;
    }
}
