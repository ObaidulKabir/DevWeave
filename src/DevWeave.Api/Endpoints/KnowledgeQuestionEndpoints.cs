using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Knowledge;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Api.Endpoints;

/// <summary>
/// Review questions about Knowledge items. A person asks; the designing agent answers through MCP
/// (list_knowledge_questions, answer_knowledge_question). These routes are for people, so an agent
/// credential is refused here like everywhere else on the tenant REST surface.
/// </summary>
public static class KnowledgeQuestionEndpoints
{
    public static IEndpointRouteBuilder MapKnowledgeQuestionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}")
            .RequireAuthorization(ApiAuthorizationPolicies.Human);

        group.MapGet("/knowledge/{itemId:guid}/questions", ListForItemAsync);
        group.MapPost("/knowledge/{itemId:guid}/questions", AskAsync);
        group.MapPost("/knowledge/{itemId:guid}/questions/{questionId:guid}/withdraw", WithdrawAsync);
        group.MapGet("/projects/{projectId:guid}/knowledge-questions", ListForProjectAsync);
        return endpoints;
    }

    private static Task<IResult> ListForItemAsync(Guid tenantId, Guid itemId, HttpContext http,
        KnowledgeQuestionService service, CancellationToken ct) =>
        ExecuteAsync(() => service.ListForItemAsync(new(tenantId), AuthenticatedPrincipal.GetId(http), new(itemId), ct),
            list => Results.Ok(list.Select(Map).ToArray()));

    private static Task<IResult> AskAsync(Guid tenantId, Guid itemId, AskKnowledgeQuestionRequest request,
        HttpContext http, KnowledgeQuestionService service, CancellationToken ct) =>
        ExecuteAsync(() => service.AskAsync(new(tenantId), AuthenticatedPrincipal.GetId(http), new(itemId),
                request.Field, request.Text, ct),
            question => Results.Created($"/tenants/{tenantId}/knowledge/{itemId}/questions", Map(question)));

    private static Task<IResult> WithdrawAsync(Guid tenantId, Guid itemId, Guid questionId, HttpContext http,
        KnowledgeQuestionService service, CancellationToken ct) =>
        ExecuteAsync(() => service.WithdrawAsync(new(tenantId), AuthenticatedPrincipal.GetId(http), new(itemId), new(questionId), ct),
            question => Results.Ok(Map(question)));

    private static Task<IResult> ListForProjectAsync(Guid tenantId, Guid projectId, string? status, HttpContext http,
        KnowledgeQuestionService service, CancellationToken ct)
    {
        KnowledgeQuestionStatus? parsed = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<KnowledgeQuestionStatus>(status, ignoreCase: true, out var value) || !Enum.IsDefined(value))
                return Task.FromResult(Results.BadRequest(new { error = "status must be Open, Answered or Withdrawn." }));
            parsed = value;
        }
        return ExecuteAsync(() => service.ListForProjectAsync(new(tenantId), new(projectId), AuthenticatedPrincipal.GetId(http), parsed, ct: ct),
            list => Results.Ok(list.Select(c => Map(c.Question)).ToArray()));
    }

    public static object Map(KnowledgeQuestion question) => new
    {
        id = question.Id.Value,
        knowledgeItemId = question.KnowledgeItemId.Value,
        revisionId = question.RevisionId.Value,
        field = question.Field,
        text = question.Text,
        askedBy = question.AskedBy.Value,
        askedAt = question.AskedAt,
        status = question.Status.ToString(),
        answer = question.Answer,
        answeredBy = question.AnsweredBy?.Value,
        answeredAt = question.AnsweredAt,
    };

    private static async Task<IResult> ExecuteAsync<T>(Func<Task<T>> action, Func<T, IResult> success)
    {
        try { return success(await action()); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (UnauthorizedTenantException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (DbUpdateConcurrencyException) { return Results.Conflict(new { error = "The question changed while you were working." }); }
        catch (ProhibitedContentException) { return Results.UnprocessableEntity(new { error = "The text was rejected by content policy." }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
    }
}

public sealed record AskKnowledgeQuestionRequest(string? Field, string Text);
