using DevWeave.Application.Abstractions;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Repositories;

internal sealed class KnowledgeQuestionRepository(DevWeaveDbContext db) : IKnowledgeQuestionRepository
{
    public Task AddAsync(KnowledgeQuestion question, CancellationToken ct = default)
    {
        db.KnowledgeQuestions.Add(question);
        return Task.CompletedTask;
    }

    public Task<KnowledgeQuestion?> GetByIdAsync(TenantId tenant, ProjectId project, KnowledgeQuestionId id, CancellationToken ct = default) =>
        db.KnowledgeQuestions.SingleOrDefaultAsync(q => q.TenantId == tenant && q.ProjectId == project && q.Id == id, ct);

    public async Task<IReadOnlyList<KnowledgeQuestion>> ListForItemAsync(TenantId tenant, ProjectId project, KnowledgeItemId item, CancellationToken ct = default) =>
        await db.KnowledgeQuestions.AsNoTracking()
            .Where(q => q.TenantId == tenant && q.ProjectId == project && q.KnowledgeItemId == item)
            .OrderBy(q => q.AskedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<KnowledgeQuestion>> ListForProjectAsync(TenantId tenant, ProjectId project,
        KnowledgeQuestionStatus? status, CancellationToken ct = default) =>
        await db.KnowledgeQuestions.AsNoTracking()
            .Where(q => q.TenantId == tenant && q.ProjectId == project && (status == null || q.Status == status))
            .OrderBy(q => q.AskedAt).ToListAsync(ct);
}
