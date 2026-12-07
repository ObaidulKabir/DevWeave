using System.Text.Json.Nodes;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Planning;

public static class PlanDesignProjection
{
    public static object Outline(PlanOutlineView view) => new
    {
        nodes = view.Nodes.Select(Node).ToArray(),
        links = view.Links.Select(Link).ToArray(),
        proposals = view.Proposals.Select(Proposal).ToArray(),
    };

    public static object Node(PlanOutlineNode node) => new
    {
        itemId = node.ItemId.Value,
        rootItemId = node.RootItemId.Value,
        parentItemId = node.ParentItemId?.Value,
        node.Position,
        createdBy = node.CreatedBy.Value,
        node.CreatedAt,
    };

    public static object Link(PlanWorkLink link) => new
    {
        id = link.Id.Value,
        workItemId = link.WorkItemId.Value,
        knowledgeItemId = link.KnowledgeItemId.Value,
        revisionId = link.RevisionId.Value,
        createdBy = link.CreatedBy.Value,
        link.CreatedAt,
    };

    /// <summary>
    /// The proposal plus the draft Knowledge item created with it: where to review it and what is still missing.
    /// </summary>
    public static object ProposalWithDraft(ExpansionProposed result)
    {
        var item = result.Draft.Item;
        return new
        {
            id = result.Proposal.Id.Value,
            parentItemId = result.Proposal.ParentItemId.Value,
            result.Proposal.Key,
            result.Proposal.Title,
            result.Proposal.TypeId,
            result.Proposal.Rationale,
            proposedBy = result.Proposal.ProposedBy.Value,
            status = result.Proposal.Status.ToString(),
            resolvedItemId = result.Proposal.ResolvedItemId?.Value,
            reviewedBy = result.Proposal.ReviewedBy?.Value,
            result.Proposal.ReviewedAt,
            decisionNote = result.Proposal.DecisionNote,
            draft = new
            {
                itemId = item.Id.Value,
                key = item.Key,
                created = result.Draft.Created,
                hasContent = result.Draft.HasContent,
                state = item.State.ToString(),
                reviewState = item.ReviewState.ToString(),
                next = result.Draft.HasContent
                    ? "A human reviews and approves this draft on the Knowledge page, then accepts the proposal against it on Plan outline."
                    : "The draft has no content yet: add a revision on the Knowledge page, have it reviewed, then accept the proposal against it.",
            },
        };
    }

    public static object Proposal(PlanExpansionProposal proposal) => new
    {
        id = proposal.Id.Value,
        parentItemId = proposal.ParentItemId.Value,
        proposal.Key,
        proposal.Title,
        proposal.TypeId,
        proposal.Rationale,
        proposedBy = proposal.ProposedBy.Value,
        status = proposal.Status.ToString(),
        resolvedItemId = proposal.ResolvedItemId?.Value,
        reviewedBy = proposal.ReviewedBy?.Value,
        proposal.ReviewedAt,
        decisionNote = proposal.DecisionNote,
    };

    public static object WorkProposal(WorkItemProposal proposal) => new
    {
        id = proposal.Id.Value,
        knowledgeItemId = proposal.KnowledgeItemId.Value,
        revisionId = proposal.RevisionId.Value,
        proposal.Key,
        proposal.Title,
        proposal.Description,
        dependsOnWorkItemIds = proposal.DependsOnWorkItemIds,
        proposedBy = proposal.ProposedBy.Value,
        proposal.ProposedAt,
        status = proposal.Status.ToString(),
        resolvedWorkItemId = proposal.ResolvedWorkItemId?.Value,
        reviewedBy = proposal.ReviewedBy?.Value,
        proposal.ReviewedAt,
        decisionNote = proposal.DecisionNote,
    };

    /// <summary>A filed work proposal with the dependencies split by where they came from.</summary>
    public static object WorkProposed(WorkProposed result) => new
    {
        id = result.Proposal.Id.Value,
        knowledgeItemId = result.Proposal.KnowledgeItemId.Value,
        revisionId = result.Proposal.RevisionId.Value,
        result.Proposal.Key,
        result.Proposal.Title,
        status = result.Proposal.Status.ToString(),
        dependsOn = new
        {
            named = result.NamedDependencies.Select(id => id.Value).ToArray(),
            inferredFromGraph = result.InferredDependencies.Select(id => id.Value).ToArray(),
        },
        next = "A person reviews this on the Work page and creates the work item; until then nothing is claimable.",
    };

    /// <summary>A relationship with the sentence it stands for, so nobody has to look its two items up.</summary>
    public static object Relation(RelationshipView view) => new
    {
        id = view.Relationship.Id.Value,
        view.Relationship.RelationTypeCode,
        reads = Sentence(view.Source, view.Relationship.RelationTypeCode, view.Target),
        sourceItemId = view.Source.Id.Value,
        sourceKey = view.Source.Key,
        targetItemId = view.Target.Id.Value,
        targetKey = view.Target.Key,
        view.Relationship.Rationale,
        details = Json(view.Relationship.Details),
    };

    public static object RelationProposal(RelationProposalView view) => new
    {
        id = view.Proposal.Id.Value,
        view.Proposal.RelationTypeCode,
        reads = Sentence(view.Source, view.Proposal.RelationTypeCode, view.Target),
        sourceItemId = view.Source.Id.Value,
        sourceKey = view.Source.Key,
        targetItemId = view.Target.Id.Value,
        targetKey = view.Target.Key,
        view.Proposal.Rationale,
        details = Json(view.Proposal.Details),
        replaces = view.Replaces is not { } replaced ? null : new
        {
            id = replaced.Id.Value,
            replaced.RelationTypeCode,
            reads = replaced.SourceItemId == view.Source.Id
                ? Sentence(view.Source, replaced.RelationTypeCode, view.Target)
                : Sentence(view.Target, replaced.RelationTypeCode, view.Source),
            replaced.Rationale,
            details = Json(replaced.Details),
            status = replaced.Status.ToString(),
        },
        proposedBy = view.Proposal.ProposedBy.Value,
        view.Proposal.ProposedAt,
        status = view.Proposal.Status.ToString(),
        resolvedRelationshipId = view.Proposal.ResolvedRelationshipId?.Value,
        reviewedBy = view.Proposal.ReviewedBy?.Value,
        view.Proposal.ReviewedAt,
        decisionNote = view.Proposal.DecisionNote,
    };

    /// <summary>What an agent reads: the relations, and what became of the ones it proposed.</summary>
    public static object Relations(ProjectRelations result) => new
    {
        relations = result.Relations.Select(Relation).ToArray(),
        truncated = result.Truncated,
        yourProposals = result.OwnProposals.Select(RelationProposal).ToArray(),
    };

    public static object RelationsProposed(IReadOnlyList<RelationProposalView> filed) => new
    {
        proposals = filed.Select(RelationProposal).ToArray(),
        next = "A person accepts or rejects each one on the Relations page; until then the design has not changed. " +
               "list_relations shows the decision and the note that came with it.",
    };

    private static string Sentence(KnowledgeItem source, string relationTypeCode, KnowledgeItem target) =>
        $"{source.Title} {RelationPhrases.Phrase(relationTypeCode)} {target.Title}";

    private static JsonNode? Json(string? text) => text is null ? null : JsonNode.Parse(text);
}
