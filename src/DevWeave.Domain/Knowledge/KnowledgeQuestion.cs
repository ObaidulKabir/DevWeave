using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Knowledge;

public sealed record KnowledgeQuestionId(Guid Value)
{
    public static KnowledgeQuestionId New() => new(Guid.NewGuid());
}

public enum KnowledgeQuestionStatus
{
    /// <summary>Waiting for the designing agent to answer.</summary>
    Open = 1,
    Answered = 2,
    /// <summary>The reviewer no longer needs an answer.</summary>
    Withdrawn = 3,
}

/// <summary>
/// A reviewer's question about one revision of a Knowledge item, optionally about one field of it. The designing agent
/// answers in text. An answer never changes the item: only a person (or a reviewed proposal) changes design, so the
/// question stays a record of what was asked and what was said before the reviewer decided.
/// </summary>
public sealed class KnowledgeQuestion
{
    public const int MaxFieldLength = 200;
    public const int MaxQuestionLength = 2000;
    public const int MaxAnswerLength = 4000;

    public KnowledgeQuestionId Id { get; private set; } = null!;
    public TenantId TenantId { get; private set; } = null!;
    public ProjectId ProjectId { get; private set; } = null!;
    public KnowledgeItemId KnowledgeItemId { get; private set; } = null!;
    /// <summary>The revision the reviewer was reading when they asked. The item may have moved on since.</summary>
    public KnowledgeRevisionId RevisionId { get; private set; } = null!;
    /// <summary>The content field the question is about (for example "acceptanceCriteria"), or null for the whole item.</summary>
    public string? Field { get; private set; }
    public string Text { get; private set; } = "";
    public PrincipalId AskedBy { get; private set; } = null!;
    public DateTimeOffset AskedAt { get; private set; }
    public KnowledgeQuestionStatus Status { get; private set; }
    public string? Answer { get; private set; }
    public PrincipalId? AnsweredBy { get; private set; }
    public DateTimeOffset? AnsweredAt { get; private set; }

    private KnowledgeQuestion() { }

    public static KnowledgeQuestion Ask(TenantId tenant, ProjectId project, KnowledgeItemId item, KnowledgeRevisionId revision,
        string? field, string text, PrincipalId asker)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > MaxQuestionLength)
            throw new ArgumentException($"A question needs text of at most {MaxQuestionLength} characters.");
        if (field is { Length: > MaxFieldLength })
            throw new ArgumentException($"The field name is limited to {MaxFieldLength} characters.");
        return new KnowledgeQuestion
        {
            Id = KnowledgeQuestionId.New(), TenantId = tenant, ProjectId = project, KnowledgeItemId = item, RevisionId = revision,
            Field = string.IsNullOrWhiteSpace(field) ? null : field.Trim(), Text = text.Trim(), AskedBy = asker,
            AskedAt = DateTimeOffset.UtcNow, Status = KnowledgeQuestionStatus.Open,
        };
    }

    public void RecordAnswer(PrincipalId agent, string answer)
    {
        if (Status != KnowledgeQuestionStatus.Open)
            throw new InvalidOperationException("The question is no longer open.");
        if (string.IsNullOrWhiteSpace(answer) || answer.Trim().Length > MaxAnswerLength)
            throw new ArgumentException($"An answer needs text of at most {MaxAnswerLength} characters.");
        Answer = answer.Trim();
        AnsweredBy = agent;
        AnsweredAt = DateTimeOffset.UtcNow;
        Status = KnowledgeQuestionStatus.Answered;
    }

    public void Withdraw()
    {
        if (Status != KnowledgeQuestionStatus.Open)
            throw new InvalidOperationException("Only an open question can be withdrawn.");
        Status = KnowledgeQuestionStatus.Withdrawn;
    }
}
