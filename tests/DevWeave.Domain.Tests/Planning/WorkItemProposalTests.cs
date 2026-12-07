using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Tests.Planning;

public sealed class WorkItemProposalTests
{
    [Fact]
    public void A_proposal_requires_a_key_a_title_and_a_description_within_the_field_limits()
    {
        Assert.Throws<ArgumentException>(() => Propose(" ", "Title", "Body"));
        Assert.Throws<ArgumentException>(() => Propose(new string('k', 101), "Title", "Body"));
        Assert.Throws<ArgumentException>(() => Propose("W-1", " ", "Body"));
        Assert.Throws<ArgumentException>(() => Propose("W-1", new string('t', 201), "Body"));
        Assert.Throws<ArgumentException>(() => Propose("W-1", "Title", " "));
        Assert.Throws<ArgumentException>(() => Propose("W-1", "Title", new string('d', 4001)));

        var proposal = Propose("  W-1  ", "  Save a cake  ", "  A customer can save one.  ", WorkItemId.New(), WorkItemId.New());
        var repeated = proposal.DependsOnWorkItemIds[0];
        Assert.Equal("W-1", proposal.Key);
        Assert.Equal("Save a cake", proposal.Title);
        Assert.Equal("A customer can save one.", proposal.Description);
        Assert.Equal(2, proposal.DependsOnWorkItemIds.Count);
        Assert.Equal(PlanProposalStatus.Proposed, proposal.Status);

        var collapsed = Propose("W-2", "Title", "Body", new WorkItemId(repeated), new WorkItemId(repeated));
        Assert.Equal([repeated], collapsed.DependsOnWorkItemIds);
    }

    [Fact]
    public void Deciding_records_the_outcome_once_and_keeps_a_short_reason()
    {
        var reviewer = PrincipalId.New();
        var created = WorkItemId.New();
        var accepted = Propose("W-1", "Title", "Body");

        Assert.Throws<ArgumentException>(() => accepted.Decide(reviewer, created, new string('n', 2001)));
        accepted.Decide(reviewer, created, "  Small enough  ");
        Assert.Equal(PlanProposalStatus.Accepted, accepted.Status);
        Assert.Equal(created, accepted.ResolvedWorkItemId);
        Assert.Equal(reviewer, accepted.ReviewedBy);
        Assert.Equal("Small enough", accepted.DecisionNote);
        Assert.NotNull(accepted.ReviewedAt);
        Assert.Throws<InvalidOperationException>(() => accepted.Decide(reviewer, null, "changed my mind"));

        var rejected = Propose("W-2", "Title", "Body");
        rejected.Decide(reviewer, null, "  ");
        Assert.Equal(PlanProposalStatus.Rejected, rejected.Status);
        Assert.Null(rejected.ResolvedWorkItemId);
        Assert.Null(rejected.DecisionNote);
    }

    private static WorkItemProposal Propose(string key, string title, string description, params WorkItemId[] dependsOn) =>
        WorkItemProposal.Propose(
            new TenantId(Guid.NewGuid()), new ProjectId(Guid.NewGuid()), KnowledgeItemId.New(), KnowledgeRevisionId.New(),
            key, title, description, dependsOn, PrincipalId.New());
}
