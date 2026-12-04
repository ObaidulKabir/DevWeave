using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Knowledge;

/// <summary>A question with what an answerer needs to understand it: the item and the revision the reviewer was reading.</summary>
public sealed record KnowledgeQuestionContext(
    KnowledgeQuestion Question,
    KnowledgeItem Item,
    KnowledgeRevision? Revision);

/// <summary>
/// Review questions between a person and the agent that designed an item. A reviewer asks about a revision (or one
/// field of it); an agent with the planning grant reads the open questions and answers in text. An answer never changes
/// the item, so approving still rests on what the reviewer read, not on a promise.
/// </summary>
public sealed class KnowledgeQuestionService(
    IKnowledgeQuestionRepository questions,
    IKnowledgeItemRepository items,
    IKnowledgeRevisionRepository revisions,
    IProjectRepository projects,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IAgentGrantRepository grants,
    IAgentCredentialRepository credentials,
    IContentInspector inspector,
    IAuditRepository audit,
    IUnitOfWork uow)
{
    public async Task<KnowledgeQuestion> AskAsync(TenantId tenant, PrincipalId actor, KnowledgeItemId itemId,
        string? field, string text, CancellationToken ct = default)
    {
        var item = await RequireItemAsync(tenant, itemId, ct);
        var (principal, _) = await AuthorizeAsync(tenant, item.ProjectId, actor, write: true, ct);
        if (principal.Type != PrincipalType.Human)
            throw new UnauthorizedTenantException("Only a person asks review questions.");
        if (item.CurrentRevisionId is null)
            throw new ConflictException("The item has no revision to ask about yet.");

        var question = KnowledgeQuestion.Ask(tenant, item.ProjectId, itemId, item.CurrentRevisionId, field, text, actor);
        await InspectAsync(question.Text, ct);

        await questions.AddAsync(question, ct);
        await audit.AddAsync(Record(tenant, actor, "knowledge.question.asked", question, new
        {
            projectId = item.ProjectId.Value,
            knowledgeItemId = itemId.Value,
            revisionId = item.CurrentRevisionId.Value,
            field = question.Field,
        }), ct);
        await uow.SaveChangesAsync(ct);
        return question;
    }

    public async Task<IReadOnlyList<KnowledgeQuestion>> ListForItemAsync(TenantId tenant, PrincipalId actor,
        KnowledgeItemId itemId, CancellationToken ct = default)
    {
        var item = await RequireItemAsync(tenant, itemId, ct);
        var (principal, ceiling) = await AuthorizeAsync(tenant, item.ProjectId, actor, write: false, ct);
        if (principal.Type != PrincipalType.Human && item.Classification > ceiling)
            throw new NotFoundException("Knowledge item was not found.");
        return await questions.ListForItemAsync(tenant, item.ProjectId, itemId, ct);
    }

    /// <summary>The project's questions, optionally only those still open. An agent sees only items inside its classification ceiling.</summary>
    public async Task<IReadOnlyList<KnowledgeQuestionContext>> ListForProjectAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, KnowledgeQuestionStatus? status, KnowledgeItemId? onlyItem = null, bool withContent = false,
        CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: false, ct);
        var all = await questions.ListForProjectAsync(tenant, project, status, ct);
        var result = new List<KnowledgeQuestionContext>();
        foreach (var question in all.Where(q => onlyItem is null || q.KnowledgeItemId == onlyItem))
        {
            var item = await items.GetByIdAsync(tenant, question.KnowledgeItemId, ct);
            if (item is null || item.ProjectId != project)
                continue;
            if (principal.Type != PrincipalType.Human && item.Classification > ceiling)
                continue;
            var revision = withContent ? await revisions.GetByIdAsync(tenant, question.RevisionId, ct) : null;
            result.Add(new KnowledgeQuestionContext(question, item, revision));
        }
        return result;
    }

    /// <summary>An agent with the planning grant answers an open question about an item it is cleared to read.</summary>
    public async Task<KnowledgeQuestionContext> AnswerAsync(TenantId tenant, ProjectId project, PrincipalId actor,
        KnowledgeQuestionId questionId, string answer, CancellationToken ct = default)
    {
        var (principal, ceiling) = await AuthorizeAsync(tenant, project, actor, write: true, ct);
        if (principal.Type != PrincipalType.AiAgent)
            throw new UnauthorizedTenantException("Only the designing agent answers review questions.");
        var question = await questions.GetByIdAsync(tenant, project, questionId, ct)
            ?? throw new NotFoundException("Question was not found in this project.");
        var item = await RequireItemAsync(tenant, question.KnowledgeItemId, ct);
        if (item.ProjectId != project || item.Classification > ceiling)
            throw new NotFoundException("Question was not found in this project.");
        if (question.Status != KnowledgeQuestionStatus.Open)
            throw new ConflictException("The question is no longer open.");

        await InspectAsync(answer ?? "", ct);
        question.RecordAnswer(actor, answer!);
        await audit.AddAsync(Record(tenant, actor, "knowledge.question.answered", question, new
        {
            projectId = project.Value,
            knowledgeItemId = item.Id.Value,
            revisionId = question.RevisionId.Value,
        }), ct);
        await uow.SaveChangesAsync(ct);
        return new KnowledgeQuestionContext(question, item, null);
    }

    public async Task<KnowledgeQuestion> WithdrawAsync(TenantId tenant, PrincipalId actor, KnowledgeItemId itemId,
        KnowledgeQuestionId questionId, CancellationToken ct = default)
    {
        var item = await RequireItemAsync(tenant, itemId, ct);
        var (principal, _) = await AuthorizeAsync(tenant, item.ProjectId, actor, write: true, ct);
        if (principal.Type != PrincipalType.Human)
            throw new UnauthorizedTenantException("Only a person withdraws a review question.");
        var question = await questions.GetByIdAsync(tenant, item.ProjectId, questionId, ct);
        if (question is null || question.KnowledgeItemId != itemId)
            throw new NotFoundException("Question was not found for this item.");
        if (question.Status != KnowledgeQuestionStatus.Open)
            throw new ConflictException("Only an open question can be withdrawn.");

        question.Withdraw();
        await audit.AddAsync(Record(tenant, actor, "knowledge.question.withdrawn", question, new
        {
            projectId = item.ProjectId.Value,
            knowledgeItemId = itemId.Value,
        }), ct);
        await uow.SaveChangesAsync(ct);
        return question;
    }

    private async Task InspectAsync(string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { text }));
        var inspection = await inspector.InspectAsync("", "application/json", bytes, ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ProhibitedContentException("The text was rejected by content policy.", inspection.Reasons);
    }

    private static AuditRecord Record(TenantId tenant, PrincipalId actor, string action, KnowledgeQuestion question, object metadata) =>
        AuditRecord.Record(tenant, actor, action, "KnowledgeQuestion", question.Id.Value.ToString(),
            JsonSerializer.Serialize(metadata), correlationId: null);

    private async Task<KnowledgeItem> RequireItemAsync(TenantId tenant, KnowledgeItemId id, CancellationToken ct) =>
        await items.GetByIdAsync(tenant, id, ct)
            ?? throw new NotFoundException("Knowledge item was not found.");

    private async Task<(Principal Principal, Classification Ceiling)> AuthorizeAsync(TenantId tenant, ProjectId project,
        PrincipalId actor, bool write, CancellationToken ct)
    {
        _ = await projects.GetByIdAsync(tenant, project, ct)
            ?? throw new NotFoundException("Project was not found.");
        var principal = await principals.GetByIdAsync(tenant, actor, ct);
        if (principal is null || !principal.IsActive)
            throw new NotFoundException("Actor was not found.");
        var member = (await memberships.ListByPrincipalAsync(tenant, actor, ct))
            .FirstOrDefault(m => m.ProjectId == project && m.Status == ProjectMembershipStatus.Active)
            ?? throw new NotFoundException("Project was not found.");
        if (principal.Type == PrincipalType.Human)
        {
            if (write && member.Role == ProjectRole.Viewer)
                throw new NotFoundException("Project was not found.");
            return (principal, Classification.Restricted);
        }
        if (principal.Type != PrincipalType.AiAgent)
            throw new UnauthorizedTenantException("Actor cannot use review questions.");
        if (!(await credentials.ListForAgentAsync(tenant, actor, ct)).Any(c => c.IsActive(DateTimeOffset.UtcNow)))
            throw new UnauthorizedTenantException("Agent has no active credential.");
        var authorized = (await grants.ListForAgentAsync(tenant, actor, ct))
            .Where(g => g.IsActive(DateTimeOffset.UtcNow) && g.CoversProject(project) &&
                        (g.Capability == AgentCapability.WriteKnowledge ||
                         (!write && g.Capability == AgentCapability.ReadKnowledge)))
            .ToArray();
        if (authorized.Length == 0)
            throw new UnauthorizedTenantException("Agent lacks a project planning capability.");
        return (principal, authorized.Max(g => g.ClassificationCeiling));
    }
}
