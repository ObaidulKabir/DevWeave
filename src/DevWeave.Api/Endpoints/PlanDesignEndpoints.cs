using System.Text.Json;
using DevWeave.Api.Security;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Planning;
using DevWeave.Application.Relations;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Api.Endpoints;

public static class PlanDesignEndpoints
{
    public static IEndpointRouteBuilder MapPlanDesignEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenants/{tenantId:guid}/projects/{projectId:guid}/plan")
            .RequireAuthorization(ApiAuthorizationPolicies.Human);
        group.MapGet("/", ReadAsync);
        group.MapPost("/outline", AttachAsync);
        group.MapPost("/outline/move", MoveAsync);
        group.MapPost("/outline/detach", DetachAsync);
        group.MapPost("/work-links", LinkAsync);
        group.MapPost("/work-links/remove", UnlinkAsync);
        group.MapPost("/proposals", ProposeAsync);
        group.MapPost("/proposals/{proposalId:guid}/decide", DecideAsync);
        group.MapGet("/work-proposals", ListWorkProposalsAsync);
        group.MapPost("/work-proposals", ProposeWorkAsync);
        group.MapPost("/work-proposals/{proposalId:guid}/decide", DecideWorkAsync);
        group.MapGet("/bundle", ReadBundleAsync);
        group.MapGet("/relation-proposals", ListRelationProposalsAsync);
        group.MapPost("/relation-proposals", ProposeRelationsAsync);
        group.MapPost("/relation-proposals/{proposalId:guid}/decide", DecideRelationAsync);
        return endpoints;
    }

    private static async Task<IResult> ListWorkProposalsAsync(Guid tenantId, Guid projectId, HttpContext http,
        PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.ListWorkProposalsAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), ct), list => Results.Ok(list.Select(PlanDesignProjection.WorkProposal).ToArray()));

    private static async Task<IResult> ProposeWorkAsync(Guid tenantId, Guid projectId, ProposeWorkRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.ProposeWorkAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(request.KnowledgeItemId), request.Key, request.Title,
            request.Description, (request.DependsOn ?? []).Select(id => new WorkItemId(id)).ToArray(), ct),
            result => Results.Created($"/tenants/{tenantId}/projects/{projectId}/plan/work-proposals/{result.Proposal.Id.Value}",
                PlanDesignProjection.WorkProposed(result)));

    private static async Task<IResult> DecideWorkAsync(Guid tenantId, Guid projectId, Guid proposalId,
        DecideWorkRequest request, HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.DecideWorkAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(proposalId), request.Accept, request.Note, ct),
            result => Results.Ok(new
            {
                proposal = PlanDesignProjection.WorkProposal(result.Proposal),
                workItemId = result.Work?.Id.Value,
            }));

    /// <summary>What an agent receives with a work item or a design item, for a person to check. The limit is the agent's, Internal unless given.</summary>
    private static async Task<IResult> ReadBundleAsync(Guid tenantId, Guid projectId, Guid? workItemId, Guid? knowledgeItemId,
        Classification? classification, HttpContext http, ImplementationBundles bundles, CancellationToken ct) =>
        await ExecuteAsync(() =>
        {
            var actor = AuthenticatedPrincipal.GetId(http);
            var limit = classification ?? Classification.Internal;
            return workItemId is { } work ? bundles.ForWorkAsync(new(tenantId), new(projectId), actor, new(work), limit, ct)
                : knowledgeItemId is { } item ? bundles.ForItemAsync(new(tenantId), new(projectId), actor, new(item), limit, ct)
                : throw new ArgumentException("Give workItemId or knowledgeItemId.");
        }, bundle => Results.Ok(BundleProjection.Project(bundle)));

    private static async Task<IResult> ListRelationProposalsAsync(Guid tenantId, Guid projectId, HttpContext http,
        PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.ListRelationProposalsAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), ct), list => Results.Ok(list.Select(PlanDesignProjection.RelationProposal).ToArray()));

    private static async Task<IResult> ProposeRelationsAsync(Guid tenantId, Guid projectId, ProposeRelationsRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.ProposeRelationsAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), (request.Relations ?? []).Select(relation => relation.ToDraft()).ToArray(), ct),
            filed => Results.Created($"/tenants/{tenantId}/projects/{projectId}/plan/relation-proposals",
                PlanDesignProjection.RelationsProposed(filed)));

    private static async Task<IResult> DecideRelationAsync(Guid tenantId, Guid projectId, Guid proposalId,
        DecideRelationRequest request, HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.DecideRelationAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(proposalId), request.Accept, request.Note, ct),
            result => Results.Ok(new
            {
                proposalId = result.Proposal.Id.Value,
                status = result.Proposal.Status.ToString(),
                relationshipId = result.Relationship?.Id.Value,
            }));

    private static async Task<IResult> ReadAsync(Guid tenantId, Guid projectId, HttpContext http,
        PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.ReadAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), ct), view => Results.Ok(PlanDesignProjection.Outline(view)));

    private static async Task<IResult> AttachAsync(Guid tenantId, Guid projectId, AttachOutlineRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.AttachAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(request.ItemId),
            request.ParentItemId is { } parent ? new(parent) : null, request.Position, ct),
            node => Results.Created($"/tenants/{tenantId}/projects/{projectId}/plan/outline", PlanDesignProjection.Node(node)));

    private static async Task<IResult> MoveAsync(Guid tenantId, Guid projectId, MoveOutlineRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.MoveAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(request.ItemId), new(request.NewParentItemId), request.Position, ct),
            node => Results.Ok(PlanDesignProjection.Node(node)));

    private static async Task<IResult> DetachAsync(Guid tenantId, Guid projectId, DetachOutlineRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(async () =>
        {
            await service.DetachAsync(new(tenantId), new(projectId),
                AuthenticatedPrincipal.GetId(http), new(request.ItemId), ct);
            return true;
        }, _ => Results.NoContent());

    private static async Task<IResult> LinkAsync(Guid tenantId, Guid projectId, CreatePlanWorkLinkRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.LinkAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(request.WorkItemId), new(request.KnowledgeItemId),
            new(request.RevisionId), ct),
            link => Results.Created($"/tenants/{tenantId}/projects/{projectId}/plan/work-links", PlanDesignProjection.Link(link)));

    private static async Task<IResult> UnlinkAsync(Guid tenantId, Guid projectId, RemovePlanWorkLinkRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.UnlinkAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(request.WorkItemId), new(request.KnowledgeItemId), ct),
            removed => Results.Ok(new { removed }));

    private static async Task<IResult> ProposeAsync(Guid tenantId, Guid projectId, ProposeExpansionRequest request,
        HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.ProposeWithDraftAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(request.ParentItemId), request.Key,
            request.Title, request.TypeId, request.Rationale, ct),
            result => Results.Created($"/tenants/{tenantId}/projects/{projectId}/plan/proposals/{result.Proposal.Id.Value}", PlanDesignProjection.ProposalWithDraft(result)));

    private static async Task<IResult> DecideAsync(Guid tenantId, Guid projectId, Guid proposalId,
        DecideExpansionRequest request, HttpContext http, PlanDesignService service, CancellationToken ct) =>
        await ExecuteAsync(() => service.DecideAsync(new(tenantId), new(projectId),
            AuthenticatedPrincipal.GetId(http), new(proposalId),
            request.AcceptedItemId is { } id ? new(id) : null, request.Note, ct), proposal => Results.Ok(PlanDesignProjection.Proposal(proposal)));

    private static async Task<IResult> ExecuteAsync<T>(Func<Task<T>> action, Func<T, IResult> success)
    {
        try { return success(await action()); }
        catch (NotFoundException) { return Results.NotFound(); }
        catch (UnauthorizedTenantException) { return Results.NotFound(); }
        catch (ConflictException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (CrossProjectReferenceException ex) { return Results.Conflict(new { error = ex.Message }); }
        catch (RelationTypeMismatchException ex) when (ex.IsConflict) { return Results.Conflict(new { error = ex.Message }); }
        catch (RelationTypeMismatchException ex) { return Results.UnprocessableEntity(new { error = ex.Message }); }
        catch (PayloadValidationException ex) { return Results.UnprocessableEntity(new { error = string.Join(" ", ex.Issues.Select(i => $"{i.Path}: {i.Message}")) }); }
        catch (DbUpdateConcurrencyException) { return Results.Conflict(new { error = "Planning record changed during review." }); }
        catch (DbUpdateException) { return Results.Conflict(new { error = "Planning record conflicts with existing project data." }); }
        catch (ProhibitedContentException) { return Results.UnprocessableEntity(new { error = "Proposal rejected by content policy." }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
    }
}

public sealed record AttachOutlineRequest(Guid ItemId, Guid? ParentItemId, int Position);
public sealed record MoveOutlineRequest(Guid ItemId, Guid NewParentItemId, int Position);
public sealed record DetachOutlineRequest(Guid ItemId);
public sealed record CreatePlanWorkLinkRequest(Guid WorkItemId, Guid KnowledgeItemId, Guid RevisionId);
public sealed record RemovePlanWorkLinkRequest(Guid WorkItemId, Guid KnowledgeItemId);
public sealed record ProposeExpansionRequest(Guid ParentItemId, string Key, string Title, string TypeId, string Rationale);
/// <summary>Owner decision on an expansion proposal. A null AcceptedItemId rejects it; Note records why.</summary>
public sealed record DecideExpansionRequest(Guid? AcceptedItemId, string? Note = null);

public sealed record ProposeWorkRequest(Guid KnowledgeItemId, string Key, string Title, string Description, Guid[]? DependsOn = null);
/// <summary>Owner decision on a work proposal: Accept creates the work item (linked and wired), otherwise it is rejected.</summary>
public sealed record DecideWorkRequest(bool Accept, string? Note = null);

public sealed record ProposeRelationsRequest(ProposedRelationRequest[]? Relations);
/// <summary>One relation to propose. ReplacesRelationshipId corrects a relationship between the same two items.</summary>
public sealed record ProposedRelationRequest(Guid SourceItemId, Guid TargetItemId, string RelationTypeCode, string Rationale,
    JsonElement? Details = null, Guid? ReplacesRelationshipId = null)
{
    public RelationshipDraft ToDraft() => new(new(SourceItemId), new(TargetItemId), RelationTypeCode, Rationale,
        Details is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } details ? details.GetRawText() : null,
        ReplacesRelationshipId is { } replaces ? new RelationshipId(replaces) : null);
}
/// <summary>Owner decision on a proposed relation: Accept creates the relationship, otherwise it is rejected.</summary>
public sealed record DecideRelationRequest(bool Accept, string? Note = null);
