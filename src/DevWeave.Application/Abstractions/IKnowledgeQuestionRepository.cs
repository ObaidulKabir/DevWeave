using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Abstractions;

public interface IKnowledgeQuestionRepository
{
    Task AddAsync(KnowledgeQuestion question, CancellationToken ct = default);

    Task<KnowledgeQuestion?> GetByIdAsync(TenantId tenant, ProjectId project, KnowledgeQuestionId id, CancellationToken ct = default);

    Task<IReadOnlyList<KnowledgeQuestion>> ListForItemAsync(TenantId tenant, ProjectId project, KnowledgeItemId item, CancellationToken ct = default);

    /// <summary>Every question in the project, oldest first. Pass a status to keep only those.</summary>
    Task<IReadOnlyList<KnowledgeQuestion>> ListForProjectAsync(TenantId tenant, ProjectId project,
        KnowledgeQuestionStatus? status, CancellationToken ct = default);
}
