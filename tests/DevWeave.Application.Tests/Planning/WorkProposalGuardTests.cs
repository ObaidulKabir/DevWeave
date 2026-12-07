using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Application.Planning;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Tests.Planning;

public sealed class WorkProposalGuardTests
{
    [Fact]
    public async Task A_proposal_is_refused_when_the_item_is_unreviewed_hidden_or_already_named()
    {
        var world = new World();
        var plain = world.Reviewed("FR-1", Classification.Internal);
        var secret = world.Reviewed("FR-SECRET", Classification.Restricted);
        var child = world.Reviewed("FR-CHILD", Classification.Internal);
        world.Outline(plain);
        world.Outline(secret);
        world.Outline(child, secret);

        var unreviewed = KnowledgeItem.Create(world.Tenant, world.Project.Id, "FR-DRAFT", "Draft", Classification.Internal,
            RepresentationKind.Text, "doc.note", "1.0", world.Owner.Id);
        world.Items.Items.Add(unreviewed);
        world.Outline(unreviewed);

        var service = world.Service();
        var draft = await Assert.ThrowsAsync<ConflictException>(() =>
            world.Propose(service, world.Agent.Id, unreviewed, "W-DRAFT"));
        Assert.Contains("human-reviewed", draft.Message, StringComparison.Ordinal);

        var hidden = await Assert.ThrowsAsync<NotFoundException>(() =>
            world.Propose(service, world.Agent.Id, secret, "W-SECRET"));
        Assert.Contains("not accessible", hidden.Message, StringComparison.Ordinal);
        var hiddenChild = await Assert.ThrowsAsync<NotFoundException>(() =>
            world.Propose(service, world.Agent.Id, child, "W-CHILD"));
        Assert.Contains("not accessible", hiddenChild.Message, StringComparison.Ordinal);

        world.Work.Items.Add(WorkItem.Create(world.Tenant, world.Project.Id, "W-1", "Taken", "Body", null, null, null, WorkPriority.Normal, world.Owner.Id));
        var taken = await Assert.ThrowsAsync<ConflictException>(() =>
            world.Propose(service, world.Agent.Id, plain, "W-1"));
        Assert.Contains("already exists", taken.Message, StringComparison.Ordinal);

        await world.Propose(service, world.Agent.Id, plain, "W-2");
        var waiting = await Assert.ThrowsAsync<ConflictException>(() =>
            world.Propose(service, world.Agent.Id, plain, "W-2"));
        Assert.Contains("already waiting", waiting.Message, StringComparison.Ordinal);

        var missing = KnowledgeItem.Create(world.Tenant, world.Project.Id, "FR-LOOSE", "Loose", Classification.Internal,
            RepresentationKind.Text, "doc.note", "1.0", world.Owner.Id);
        var revision = missing.AddRevision("1.0", "{}", world.Owner.Id, "seed", null, null, 0);
        missing.Approve(revision.Id);
        world.Items.Items.Add(missing);
        var outside = await Assert.ThrowsAsync<NotFoundException>(() =>
            world.Propose(service, world.Agent.Id, missing, "W-LOOSE"));
        Assert.Contains("not accessible", outside.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Content_the_policy_refuses_never_becomes_a_proposal()
    {
        var world = new World();
        var item = world.Reviewed("FR-1", Classification.Internal);
        world.Outline(item);
        world.Inspector.Verdict = ContentVerdict.Reject;

        var refused = await Assert.ThrowsAsync<ProhibitedContentException>(() =>
            world.Propose(world.Service(), world.Agent.Id, item, "W-1"));

        Assert.Contains("AKIA", Assert.Single(refused.Reasons), StringComparison.Ordinal);
        Assert.Empty(world.Plans.Proposals);
    }

    [Fact]
    public async Task A_person_decides_once_and_an_agent_sees_only_its_own_visible_proposals()
    {
        var world = new World();
        var plain = world.Reviewed("FR-1", Classification.Internal);
        var secret = world.Reviewed("FR-SECRET", Classification.Restricted);
        world.Outline(plain);
        world.Outline(secret);
        var service = world.Service();
        var own = (await world.Propose(service, world.Agent.Id, plain, "W-1")).Proposal;
        var otherAgent = world.AgentWith("other@example.test");
        var theirs = (await world.Propose(service, otherAgent.Id, plain, "W-2")).Proposal;
        var hidden = WorkItemProposal.Propose(world.Tenant, world.Project.Id, secret.Id, secret.CurrentRevisionId!,
            "W-SECRET", "Hidden", "Body", [], world.Agent.Id);
        world.Plans.Proposals.Add(hidden);

        var visible = await service.ListWorkProposalsAsync(world.Tenant, world.Project.Id, world.Agent.Id);
        Assert.Equal(own.Id, Assert.Single(visible).Id);

        var everything = await service.ListWorkProposalsAsync(world.Tenant, world.Project.Id, world.Owner.Id);
        Assert.Equal(3, everything.Count);
        Assert.Contains(everything, proposal => proposal.Id == theirs.Id);

        var member = world.Add("member@example.test", PrincipalType.Human, ProjectRole.Member);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.DecideWorkAsync(world.Tenant, world.Project.Id, member.Id, own.Id, accept: false, note: null));
        await Assert.ThrowsAsync<UnauthorizedTenantException>(() =>
            service.DecideWorkAsync(world.Tenant, world.Project.Id, world.Agent.Id, own.Id, accept: false, note: null));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.DecideWorkAsync(world.Tenant, world.Project.Id, world.Owner.Id, own.Id, accept: false, note: new string('n', 2001)));

        var decided = await service.DecideWorkAsync(world.Tenant, world.Project.Id, world.Owner.Id, own.Id, accept: false, note: "Too big");
        Assert.Equal(PlanProposalStatus.Rejected, decided.Proposal.Status);
        Assert.Equal("Too big", decided.Proposal.DecisionNote);
        Assert.Null(decided.Work);

        var again = await Assert.ThrowsAsync<ConflictException>(() =>
            service.DecideWorkAsync(world.Tenant, world.Project.Id, world.Owner.Id, own.Id, accept: true, note: null));
        Assert.Contains("already been decided", again.Message, StringComparison.Ordinal);
    }

    private sealed class World
    {
        public TenantId Tenant { get; } = new(Guid.NewGuid());
        public Project Project { get; }
        public Principal Owner { get; }
        public Principal Agent { get; }
        public MemoryPlans Plans { get; } = new();
        public MemoryItems Items { get; } = new();
        public MemoryWork Work { get; } = new();
        public MemoryRelationships Relationships { get; } = new();
        public MemoryProjects Projects { get; } = new();
        public MemoryPrincipals Principals { get; } = new();
        public MemoryMemberships Memberships { get; } = new();
        public MemoryGrants Grants { get; } = new();
        public MemoryCredentials Credentials { get; } = new();
        public MemoryInspector Inspector { get; } = new();
        public MemoryAudit Audit { get; } = new();

        public World()
        {
            Owner = Principal.Create(Tenant, "owner@example.test", PrincipalType.Human);
            Principals.Principals.Add(Owner);
            var profile = LifecycleProfile.Create(Tenant, "default", "Default", "1.0");
            Project = Project.Create(Tenant, "Cakes", "cakes", null, profile.Id, Owner.Id);
            Projects.Projects.Add(Project);
            Memberships.Memberships.Add(ProjectMembership.Grant(Tenant, Project.Id, Owner.Id, ProjectRole.Owner));
            Agent = AgentWith("bot@example.test");
        }

        public Principal Add(string email, PrincipalType type, ProjectRole role)
        {
            var principal = Principal.Create(Tenant, email, type);
            Principals.Principals.Add(principal);
            Memberships.Memberships.Add(ProjectMembership.Grant(Tenant, Project.Id, principal.Id, role));
            return principal;
        }

        public Principal AgentWith(string email)
        {
            var agent = Add(email, PrincipalType.AiAgent, ProjectRole.Member);
            foreach (var capability in new[] { AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge })
            {
                var grant = AgentGrant.Propose(Tenant, Project.Id, agent.Id, capability, null, Classification.Internal);
                grant.Approve(Owner.Id);
                Grants.Grants.Add(grant);
            }
            Credentials.Credentials.Add(AgentCredential.Issue(Tenant, agent.Id, "studio", "hash", null));
            return agent;
        }

        public KnowledgeItem Reviewed(string key, Classification classification)
        {
            var item = KnowledgeItem.Create(Tenant, Project.Id, key, key, classification, RepresentationKind.Text, "doc.note", "1.0", Owner.Id);
            var revision = item.AddRevision("1.0", "{}", Owner.Id, "seed", null, null, 0);
            item.Approve(revision.Id);
            Items.Items.Add(item);
            return item;
        }

        public void Outline(KnowledgeItem item, KnowledgeItem? parent = null)
        {
            var root = parent?.Id ?? item.Id;
            Plans.Nodes.Add(PlanOutlineNode.Create(Tenant, Project.Id, item.Id, root, parent?.Id, Plans.Nodes.Count, Owner.Id));
        }

        public PlanDesignService Service() => new(
            Plans, Items, null!, Work, Relationships, Projects, Principals, Memberships, Grants, Credentials, Inspector, Audit,
            null!, new CreateWorkItem(Projects, Principals, Memberships, Work, new MemoryUnitOfWork()),
            null!, null!, null!, null!, new MemoryTransactions(), new MemoryUnitOfWork());

        public Task<WorkProposed> Propose(PlanDesignService service, PrincipalId actor, KnowledgeItem item, string key) =>
            service.ProposeWorkAsync(Tenant, Project.Id, actor, item.Id, key, key, "A customer can do this.", []);
    }

    private sealed class MemoryPlans : IPlanDesignRepository
    {
        public List<PlanOutlineNode> Nodes { get; } = [];
        public List<WorkItemProposal> Proposals { get; } = [];

        public Task<PlanOutlineNode?> GetNodeAsync(TenantId tenant, ProjectId project, KnowledgeItemId item, CancellationToken ct) =>
            Task.FromResult(Nodes.FirstOrDefault(node => node.TenantId == tenant && node.ProjectId == project && node.ItemId == item));

        public Task<IReadOnlyList<PlanOutlineNode>> ListNodesAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PlanOutlineNode>>(Nodes.Where(node => node.TenantId == tenant && node.ProjectId == project).ToList());

        public Task AddNodeAsync(PlanOutlineNode node, CancellationToken ct) => throw new NotImplementedException();
        public Task RemoveNodeAsync(PlanOutlineNode node, CancellationToken ct) => throw new NotImplementedException();
        public Task<IReadOnlyList<PlanWorkLink>> ListLinksAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PlanWorkLink>>([]);
        public Task AddLinkAsync(PlanWorkLink link, CancellationToken ct) => throw new NotImplementedException();
        public Task RemoveLinkAsync(PlanWorkLink link, CancellationToken ct) => throw new NotImplementedException();
        public Task<PlanExpansionProposal?> GetProposalAsync(TenantId tenant, ProjectId project, PlanExpansionProposalId id, CancellationToken ct) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<PlanExpansionProposal>> ListProposalsAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
            throw new NotImplementedException();
        public Task AddProposalAsync(PlanExpansionProposal proposal, CancellationToken ct) => throw new NotImplementedException();

        public Task<WorkItemProposal?> GetWorkProposalAsync(TenantId tenant, ProjectId project, WorkItemProposalId id, CancellationToken ct) =>
            Task.FromResult(Proposals.FirstOrDefault(proposal => proposal.TenantId == tenant && proposal.ProjectId == project && proposal.Id == id));

        public Task<IReadOnlyList<WorkItemProposal>> ListWorkProposalsAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<WorkItemProposal>>(Proposals.Where(proposal => proposal.TenantId == tenant && proposal.ProjectId == project).ToList());

        public Task AddWorkProposalAsync(WorkItemProposal proposal, CancellationToken ct)
        {
            Proposals.Add(proposal);
            return Task.CompletedTask;
        }

        public Task<RelationProposal?> GetRelationProposalAsync(TenantId tenant, ProjectId project, RelationProposalId id, CancellationToken ct) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<RelationProposal>> ListRelationProposalsAsync(TenantId tenant, ProjectId project, CancellationToken ct) =>
            throw new NotImplementedException();
        public Task AddRelationProposalAsync(RelationProposal proposal, CancellationToken ct) => throw new NotImplementedException();
    }

    private sealed class MemoryItems : IKnowledgeItemRepository
    {
        public List<KnowledgeItem> Items { get; } = [];
        public Task AddAsync(KnowledgeItem item, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<KnowledgeItem?> GetByIdAsync(TenantId tenantId, KnowledgeItemId id, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(item => item.TenantId == tenantId && item.Id == id));
        public Task<IReadOnlyList<KnowledgeItem>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<KnowledgeItem>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<bool> KeyExistsAsync(TenantId tenantId, ProjectId projectId, string key, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class MemoryWork : IWorkPlanningRepository
    {
        public List<WorkItem> Items { get; } = [];
        public Task AddWorkItemAsync(WorkItem item, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<WorkItem?> GetWorkItemAsync(TenantId tenantId, ProjectId projectId, WorkItemId id, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(item => item.TenantId == tenantId && item.ProjectId == projectId && item.Id == id));
        public Task<IReadOnlyList<WorkItem>> ListWorkItemsAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<bool> WorkItemKeyExistsAsync(TenantId tenantId, ProjectId projectId, string key, CancellationToken ct = default) =>
            Task.FromResult(Items.Any(item => item.TenantId == tenantId && item.ProjectId == projectId && item.Key == key));
        public Task AddMilestoneAsync(Milestone milestone, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Milestone?> GetMilestoneAsync(TenantId tenantId, ProjectId projectId, MilestoneId id, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<Milestone>> ListMilestonesAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<bool> MilestoneKeyExistsAsync(TenantId tenantId, ProjectId projectId, string key, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task AddMilestoneTransitionAsync(MilestoneTransition transition, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<MilestoneTransition>> ListMilestoneTransitionsAsync(TenantId tenantId, ProjectId projectId, MilestoneId milestoneId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task AddDependencyAsync(WorkItemDependency dependency, CancellationToken ct = default) => throw new NotImplementedException();
        public Task RemoveDependencyAsync(WorkItemDependency dependency, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<WorkItemDependency>> ListDependenciesAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task AddTransitionsAsync(IReadOnlyList<WorkItemTransition> transitions, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<WorkItemTransition>> ListTransitionsAsync(TenantId tenantId, ProjectId projectId, WorkItemId itemId, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class MemoryRelationships : IRelationshipRepository
    {
        public Task AddAsync(Relationship relationship, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Relationship?> GetByIdAsync(TenantId tenantId, RelationshipId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<Relationship>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<Relationship>> ListOutgoingAsync(TenantId tenantId, KnowledgeItemId itemId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Relationship>>([]);
        public Task<IReadOnlyList<Relationship>> ListIncomingAsync(TenantId tenantId, KnowledgeItemId itemId, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class MemoryProjects : IProjectRepository
    {
        public List<Project> Projects { get; } = [];
        public Task AddAsync(Project project, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Project?> GetByIdAsync(TenantId tenantId, ProjectId id, CancellationToken ct = default) =>
            Task.FromResult(Projects.FirstOrDefault(project => project.TenantId == tenantId && project.Id == id));
        public Task<IReadOnlyList<Project>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> KeyExistsAsync(TenantId tenantId, string key, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class MemoryPrincipals : IPrincipalRepository
    {
        public List<Principal> Principals { get; } = [];
        public Task AddAsync(Principal principal, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Principal?> GetByIdAsync(TenantId tenantId, PrincipalId id, CancellationToken ct = default) =>
            Task.FromResult(Principals.FirstOrDefault(principal => principal.TenantId == tenantId && principal.Id == id));
        public Task<IReadOnlyList<Principal>> ListByTenantAndTypeAsync(TenantId tenantId, PrincipalType type, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class MemoryMemberships : IProjectMembershipRepository
    {
        public List<ProjectMembership> Memberships { get; } = [];
        public Task AddAsync(ProjectMembership membership, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ProjectMembership?> GetByIdAsync(TenantId tenantId, ProjectMembershipId id, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<ProjectMembership>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<ProjectMembership>> ListByPrincipalAsync(TenantId tenantId, PrincipalId principalId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProjectMembership>>(Memberships.Where(membership => membership.TenantId == tenantId && membership.PrincipalId == principalId).ToList());
    }

    private sealed class MemoryGrants : IAgentGrantRepository
    {
        public List<AgentGrant> Grants { get; } = [];
        public Task AddAsync(AgentGrant grant, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AgentGrant?> GetByIdAsync(TenantId tenantId, AgentGrantId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<AgentGrant>> ListForAgentAsync(TenantId tenantId, PrincipalId agentId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AgentGrant>>(Grants.Where(grant => grant.TenantId == tenantId && grant.AgentId == agentId).ToList());
    }

    private sealed class MemoryCredentials : IAgentCredentialRepository
    {
        public List<AgentCredential> Credentials { get; } = [];
        public Task AddAsync(AgentCredential credential, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AgentCredential?> GetByIdAsync(TenantId tenantId, AgentCredentialId id, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<AgentCredential>> ListForAgentAsync(TenantId tenantId, PrincipalId agentId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AgentCredential>>(Credentials.Where(credential => credential.TenantId == tenantId && credential.AgentId == agentId).ToList());
    }

    private sealed class MemoryInspector : IContentInspector
    {
        public ContentVerdict Verdict { get; set; } = ContentVerdict.Allow;

        public Task<ContentInspectionResult> InspectAsync(string fileName, string mediaType, byte[] content, CancellationToken ct = default) =>
            Task.FromResult(new ContentInspectionResult(
                Verdict, Verdict == ContentVerdict.Allow ? [] : ["Secret marker 'AKIA' detected."]));
    }

    private sealed class MemoryAudit : IAuditRepository
    {
        public Task AddAsync(AuditRecord record, CancellationToken ct = default) => Task.CompletedTask;
        public Task<AuditRecord?> GetByIdAsync(TenantId tenantId, AuditRecordId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<List<AuditRecord>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<List<AuditRecord>> ListForResourceAsync(TenantId tenantId, string resourceType, string resourceId, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class MemoryTransactions : ITransactionRunner
    {
        public Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken ct = default) => action(ct);
    }

    private sealed class MemoryUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
    }
}
