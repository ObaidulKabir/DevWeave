using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Tests.Lifecycle;

public sealed class WorkPlanningUseCaseTests
{
    [Fact]
    public async Task Creating_work_keeps_its_owner_milestone_and_dependencies()
    {
        var world = new World();
        var owner = world.Add("ann@example.test", PrincipalType.Human, ProjectRole.Member);
        var milestone = world.AddMilestone();
        var earlier = world.Item("W-0");
        var due = DateTimeOffset.UtcNow.AddDays(2);

        var created = await world.Create().ExecuteAsync(
            world.Tenant, world.Project.Id, "W-1", "Save a cake", "A customer can save one.",
            milestone.Id, owner.Id, due, WorkPriority.High, world.Owner.Id, [earlier.Id]);

        Assert.Equal("W-1", created.Key);
        Assert.Equal(milestone.Id, created.MilestoneId);
        Assert.Equal(owner.Id, created.OwnerId);
        Assert.Equal(due, created.DueAt);
        Assert.Equal(earlier.Id, Assert.Single(world.Work.Dependencies).DependsOnId);
    }

    [Fact]
    public async Task Creating_work_refuses_someone_who_cannot_write_and_an_owner_who_is_not_a_member()
    {
        var world = new World();
        var create = world.Create();
        Task CreateAs(PrincipalId actor, PrincipalId? owner = null, Guid? milestone = null, params WorkItemId[] dependsOn) =>
            create.ExecuteAsync(world.Tenant, world.Project.Id, "W-1", "Title", "Body",
                milestone is null ? null : new MilestoneId(milestone.Value), owner, null, WorkPriority.Normal, actor, dependsOn);

        await Assert.ThrowsAsync<NotFoundException>(() => CreateAs(PrincipalId.New()));
        var inactive = world.Add("gone@example.test", PrincipalType.Human, ProjectRole.Member);
        inactive.Revoke();
        var inactiveError = await Assert.ThrowsAsync<NotFoundException>(() => CreateAs(inactive.Id));
        Assert.Contains("Principal", inactiveError.Message, StringComparison.Ordinal);

        var viewer = world.Add("view@example.test", PrincipalType.Human, ProjectRole.Viewer);
        await Assert.ThrowsAsync<NotFoundException>(() => CreateAs(viewer.Id));

        var stranger = world.Add("out@example.test", PrincipalType.Human, role: null);
        var ownerError = await Assert.ThrowsAsync<NotFoundException>(() => CreateAs(world.Owner.Id, stranger.Id));
        Assert.Contains("Project", ownerError.Message, StringComparison.Ordinal);

        var retired = world.Add("retired@example.test", PrincipalType.Human, ProjectRole.Member);
        retired.Revoke();
        var retiredError = await Assert.ThrowsAsync<NotFoundException>(() => CreateAs(world.Owner.Id, retired.Id));
        Assert.Contains("Owner", retiredError.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            create.ExecuteAsync(world.Tenant, new ProjectId(Guid.NewGuid()), "W-1", "Title", "Body", null, null, null, WorkPriority.Normal, world.Owner.Id, []));
    }

    [Fact]
    public async Task Creating_work_refuses_a_duplicate_key_a_missing_milestone_and_a_bad_dependency()
    {
        var world = new World();
        var existing = world.Item("W-1");
        var create = world.Create();
        Task Create(string key, Guid? milestone, params WorkItemId[] dependsOn) =>
            create.ExecuteAsync(world.Tenant, world.Project.Id, key, "Title", "Body",
                milestone is null ? null : new MilestoneId(milestone.Value), null, null, WorkPriority.Normal, world.Owner.Id, dependsOn);

        var duplicate = await Assert.ThrowsAsync<ConflictException>(() => Create("W-1", null));
        Assert.Contains("already exists", duplicate.Message, StringComparison.Ordinal);

        var missingMilestone = await Assert.ThrowsAsync<NotFoundException>(() => Create("W-2", Guid.NewGuid()));
        Assert.Contains("Milestone", missingMilestone.Message, StringComparison.Ordinal);

        var missingDependency = await Assert.ThrowsAsync<NotFoundException>(() => Create("W-2", null, WorkItemId.New()));
        Assert.Contains("Dependency", missingDependency.Message, StringComparison.Ordinal);

        var repeated = await Assert.ThrowsAsync<ConflictException>(() => Create("W-2", null, existing.Id, existing.Id));
        Assert.Contains("once", repeated.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            create.ExecuteAsync(world.Tenant, world.Project.Id, "W-2", "Title", new string('d', 4001),
                null, null, null, WorkPriority.Normal, world.Owner.Id, []));
    }

    [Fact]
    public async Task An_owner_replans_a_work_item_and_an_unchanged_plan_is_left_alone()
    {
        var world = new World();
        var item = world.Item();
        item.Report(ReportedExecutionState.Completed, world.Owner.Id, "done", item.Version);
        var milestone = world.AddMilestone();
        var assignee = world.Add("ann@example.test", PrincipalType.Human, ProjectRole.Member);
        var due = DateTimeOffset.UtcNow.AddDays(3);
        var replan = world.Replan();

        var changed = await replan.ReplanWorkItemAsync(
            world.Tenant, world.Project.Id, item.Id, "Save a cake", "A customer can save one.",
            milestone.Id, assignee.Id, due, WorkPriority.High, world.Owner.Id, "scope grew", item.Version);

        Assert.Equal("Save a cake", changed.Title);
        Assert.Equal(ReportedExecutionState.Completed, changed.ReportedState);
        Assert.Equal(WorkItemTransitionDimension.Details, Assert.Single(world.Work.Transitions).Dimension);
        Assert.Equal("work.item.replanned", Assert.Single(world.Audit.Records).Action);

        var version = changed.Version;
        var same = await replan.ReplanWorkItemAsync(
            world.Tenant, world.Project.Id, item.Id, "Save a cake", "A customer can save one.",
            milestone.Id, assignee.Id, due, WorkPriority.High, world.Owner.Id, "again", version);
        Assert.Equal(version, same.Version);
        Assert.Single(world.Work.Transitions);
        Assert.Single(world.Audit.Records);
    }

    [Fact]
    public async Task Placing_a_work_item_in_a_milestone_keeps_its_owner_and_due_date()
    {
        var world = new World();
        var owner = world.Add("ann@example.test", PrincipalType.Human, ProjectRole.Member);
        var first = world.AddMilestone("M1");
        var later = world.AddMilestone("M2");
        var due = DateTimeOffset.UtcNow.AddDays(4);
        var created = await world.Create().ExecuteAsync(
            world.Tenant, world.Project.Id, "W-1", "Charge the card", "A valid card records a payment.",
            first.Id, owner.Id, due, WorkPriority.High, world.Owner.Id, []);

        var placed = await world.Replan().PlaceInMilestoneAsync(
            world.Tenant, world.Project.Id, created.Id, later.Id, world.Owner.Id, "Moved on the relation board.", created.Version);

        Assert.Equal(later.Id, placed.MilestoneId);
        Assert.Equal(owner.Id, placed.OwnerId);
        Assert.Equal(due, placed.DueAt);
        Assert.Equal("Charge the card", placed.Title);
        Assert.Equal(WorkPriority.High, placed.Priority);
    }

    [Fact]
    public async Task Replanning_refuses_someone_who_is_not_an_owner_and_a_plan_that_does_not_fit()
    {
        var world = new World();
        var item = world.Item();
        var replan = world.Replan();
        Task Change(PrincipalId actor, WorkItemId itemId, Guid? milestone = null, PrincipalId? owner = null, int version = 1) =>
            replan.ReplanWorkItemAsync(world.Tenant, world.Project.Id, itemId, "Next", "Body",
                milestone is null ? null : new MilestoneId(milestone.Value), owner, null, WorkPriority.Normal, actor, "because", version);

        var member = world.Add("member@example.test", PrincipalType.Human, ProjectRole.Member);
        await Assert.ThrowsAsync<NotFoundException>(() => Change(member.Id, item.Id));
        var agent = world.Add("bot@example.test", PrincipalType.AiAgent, ProjectRole.Member);
        var agentError = await Assert.ThrowsAsync<NotFoundException>(() => Change(agent.Id, item.Id));
        Assert.Contains("Principal", agentError.Message, StringComparison.Ordinal);

        var missing = await Assert.ThrowsAsync<NotFoundException>(() => Change(world.Owner.Id, WorkItemId.New()));
        Assert.Contains("Work item", missing.Message, StringComparison.Ordinal);
        var missingMilestone = await Assert.ThrowsAsync<NotFoundException>(() => Change(world.Owner.Id, item.Id, Guid.NewGuid()));
        Assert.Contains("Milestone", missingMilestone.Message, StringComparison.Ordinal);

        var stranger = world.Add("out@example.test", PrincipalType.Human, role: null);
        var ownerError = await Assert.ThrowsAsync<NotFoundException>(() => Change(world.Owner.Id, item.Id, owner: stranger.Id));
        Assert.Contains("Project", ownerError.Message, StringComparison.Ordinal);
        var retired = world.Add("retired@example.test", PrincipalType.Human, ProjectRole.Member);
        retired.Revoke();
        var retiredError = await Assert.ThrowsAsync<NotFoundException>(() => Change(world.Owner.Id, item.Id, owner: retired.Id));
        Assert.Contains("Owner", retiredError.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<WorkItemConcurrencyException>(() => Change(world.Owner.Id, item.Id, version: 9));
    }

    [Fact]
    public async Task Dependencies_can_be_added_and_removed_and_a_cycle_is_refused()
    {
        var world = new World();
        var first = world.Item("W-1");
        var second = world.Item("W-2");
        var third = world.Item("W-3");
        var replan = world.Replan();

        var added = await replan.AddDependencyAsync(world.Tenant, world.Project.Id, second.Id, first.Id, world.Owner.Id);
        Assert.Equal(first.Id, added.DependsOnId);
        Assert.Equal("work.dependency.added", Assert.Single(world.Audit.Records).Action);

        var duplicate = await Assert.ThrowsAsync<ConflictException>(() =>
            replan.AddDependencyAsync(world.Tenant, world.Project.Id, second.Id, first.Id, world.Owner.Id));
        Assert.Contains("already exists", duplicate.Message, StringComparison.Ordinal);

        await replan.AddDependencyAsync(world.Tenant, world.Project.Id, third.Id, second.Id, world.Owner.Id);
        var cycle = await Assert.ThrowsAsync<ConflictException>(() =>
            replan.AddDependencyAsync(world.Tenant, world.Project.Id, first.Id, third.Id, world.Owner.Id));
        Assert.Contains("cycle", cycle.Message, StringComparison.Ordinal);
        var self = await Assert.ThrowsAsync<ConflictException>(() =>
            replan.AddDependencyAsync(world.Tenant, world.Project.Id, first.Id, first.Id, world.Owner.Id));
        Assert.Contains("cycle", self.Message, StringComparison.Ordinal);

        var missing = await Assert.ThrowsAsync<NotFoundException>(() =>
            replan.AddDependencyAsync(world.Tenant, world.Project.Id, first.Id, WorkItemId.New(), world.Owner.Id));
        Assert.Contains("Dependency", missing.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            replan.RemoveDependencyAsync(world.Tenant, world.Project.Id, first.Id, second.Id, world.Owner.Id));
        await replan.RemoveDependencyAsync(world.Tenant, world.Project.Id, second.Id, first.Id, world.Owner.Id);
        Assert.DoesNotContain(world.Work.Dependencies, dependency => dependency.WorkItemId == second.Id && dependency.DependsOnId == first.Id);
        Assert.Contains(world.Audit.Records, record => record.Action == "work.dependency.removed");

        var member = world.Add("member@example.test", PrincipalType.Human, ProjectRole.Member);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            replan.AddDependencyAsync(world.Tenant, world.Project.Id, third.Id, first.Id, member.Id));
    }

    [Fact]
    public async Task An_owner_replans_a_milestone_and_a_blank_reason_is_refused()
    {
        var world = new World();
        var milestone = world.AddMilestone();
        var replan = world.Replan();
        var due = DateTimeOffset.UtcNow.AddDays(5);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            replan.ReplanMilestoneAsync(world.Tenant, world.Project.Id, milestone.Id, "Later", due, world.Owner.Id, " ", milestone.Version));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            replan.ReplanMilestoneAsync(world.Tenant, world.Project.Id, milestone.Id, "Later", due, world.Owner.Id, new string('r', 1001), milestone.Version));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            replan.ReplanMilestoneAsync(world.Tenant, world.Project.Id, new MilestoneId(Guid.NewGuid()), "Later", due, world.Owner.Id, "moved", 1));
        await Assert.ThrowsAsync<WorkItemConcurrencyException>(() =>
            replan.ReplanMilestoneAsync(world.Tenant, world.Project.Id, milestone.Id, "Later", due, world.Owner.Id, "moved", 9));

        var changed = await replan.ReplanMilestoneAsync(
            world.Tenant, world.Project.Id, milestone.Id, "Later", due, world.Owner.Id, "moved", milestone.Version);
        Assert.Equal("Later", changed.Title);
        Assert.Equal(due, changed.DueAt);
        Assert.Equal("milestone.replanned", Assert.Single(world.Audit.Records).Action);

        var version = changed.Version;
        var same = await replan.ReplanMilestoneAsync(
            world.Tenant, world.Project.Id, milestone.Id, "Later", due, world.Owner.Id, "again", version);
        Assert.Equal(version, same.Version);
        Assert.Single(world.Audit.Records);
    }

    private sealed class World
    {
        public TenantId Tenant { get; } = new(Guid.NewGuid());
        public Project Project { get; }
        public Principal Owner { get; }
        public InMemoryWork Work { get; } = new();
        public InMemoryPrincipals Principals { get; } = new();
        public InMemoryMemberships Memberships { get; } = new();
        public InMemoryProjects Projects { get; } = new();
        public InMemoryAudit Audit { get; } = new();

        public World()
        {
            Owner = Principal.Create(Tenant, "owner@example.test", PrincipalType.Human);
            Principals.Principals.Add(Owner);
            var profile = LifecycleProfile.Create(Tenant, "default", "Default", "1.0");
            Project = Project.Create(Tenant, "Cakes", "cakes", null, profile.Id, Owner.Id);
            Projects.Projects.Add(Project);
            Memberships.Memberships.Add(ProjectMembership.Grant(Tenant, Project.Id, Owner.Id, ProjectRole.Owner));
        }

        public CreateWorkItem Create() => new(Projects, Principals, Memberships, Work, new InMemoryUnitOfWork());

        public ReplanWork Replan() => new(Memberships, Principals, Work, Audit, new InMemoryUnitOfWork());

        public Principal Add(string email, PrincipalType type, ProjectRole? role)
        {
            var principal = Principal.Create(Tenant, email, type);
            Principals.Principals.Add(principal);
            if (role is { } granted)
                Memberships.Memberships.Add(ProjectMembership.Grant(Tenant, Project.Id, principal.Id, granted));
            return principal;
        }

        public WorkItem Item(string key = "W-1")
        {
            var item = WorkItem.Create(Tenant, Project.Id, key, "Title", "Body", null, null, null, WorkPriority.Normal, Owner.Id);
            Work.Items.Add(item);
            return item;
        }

        public Milestone AddMilestone(string key = "M1")
        {
            var milestone = Milestone.Create(Tenant, Project.Id, key, "Foundation", null, Owner.Id);
            Work.Milestones.Add(milestone);
            return milestone;
        }
    }

    private sealed class InMemoryWork : IWorkPlanningRepository
    {
        public List<WorkItem> Items { get; } = [];
        public List<Milestone> Milestones { get; } = [];
        public List<WorkItemDependency> Dependencies { get; } = [];
        public List<WorkItemTransition> Transitions { get; } = [];

        public Task AddWorkItemAsync(WorkItem item, CancellationToken ct = default)
        {
            Items.Add(item);
            return Task.CompletedTask;
        }

        public Task<WorkItem?> GetWorkItemAsync(TenantId tenantId, ProjectId projectId, WorkItemId id, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(item => item.TenantId == tenantId && item.ProjectId == projectId && item.Id == id));

        public Task<IReadOnlyList<WorkItem>> ListWorkItemsAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WorkItem>>(Items.Where(item => item.TenantId == tenantId && item.ProjectId == projectId).ToList());

        public Task<bool> WorkItemKeyExistsAsync(TenantId tenantId, ProjectId projectId, string key, CancellationToken ct = default) =>
            Task.FromResult(Items.Any(item => item.TenantId == tenantId && item.ProjectId == projectId && item.Key == key));

        public Task AddMilestoneAsync(Milestone milestone, CancellationToken ct = default)
        {
            Milestones.Add(milestone);
            return Task.CompletedTask;
        }

        public Task<Milestone?> GetMilestoneAsync(TenantId tenantId, ProjectId projectId, MilestoneId id, CancellationToken ct = default) =>
            Task.FromResult(Milestones.FirstOrDefault(milestone => milestone.TenantId == tenantId && milestone.ProjectId == projectId && milestone.Id == id));

        public Task<IReadOnlyList<Milestone>> ListMilestonesAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Milestone>>(Milestones.Where(milestone => milestone.TenantId == tenantId && milestone.ProjectId == projectId).ToList());

        public Task<bool> MilestoneKeyExistsAsync(TenantId tenantId, ProjectId projectId, string key, CancellationToken ct = default) =>
            Task.FromResult(Milestones.Any(milestone => milestone.TenantId == tenantId && milestone.ProjectId == projectId && milestone.Key == key));

        public Task AddMilestoneTransitionAsync(MilestoneTransition transition, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<MilestoneTransition>> ListMilestoneTransitionsAsync(TenantId tenantId, ProjectId projectId, MilestoneId milestoneId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MilestoneTransition>>([]);

        public Task AddDependencyAsync(WorkItemDependency dependency, CancellationToken ct = default)
        {
            Dependencies.Add(dependency);
            return Task.CompletedTask;
        }

        public Task RemoveDependencyAsync(WorkItemDependency dependency, CancellationToken ct = default)
        {
            Dependencies.Remove(dependency);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<WorkItemDependency>> ListDependenciesAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WorkItemDependency>>(Dependencies.Where(dependency => dependency.TenantId == tenantId && dependency.ProjectId == projectId).ToList());

        public Task AddTransitionsAsync(IReadOnlyList<WorkItemTransition> transitions, CancellationToken ct = default)
        {
            Transitions.AddRange(transitions);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<WorkItemTransition>> ListTransitionsAsync(TenantId tenantId, ProjectId projectId, WorkItemId itemId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WorkItemTransition>>(Transitions.Where(transition => transition.WorkItemId == itemId).ToList());
    }

    private sealed class InMemoryPrincipals : IPrincipalRepository
    {
        public List<Principal> Principals { get; } = [];

        public Task AddAsync(Principal principal, CancellationToken ct = default)
        {
            Principals.Add(principal);
            return Task.CompletedTask;
        }

        public Task<Principal?> GetByIdAsync(TenantId tenantId, PrincipalId id, CancellationToken ct = default) =>
            Task.FromResult(Principals.FirstOrDefault(principal => principal.TenantId == tenantId && principal.Id == id));

        public Task<IReadOnlyList<Principal>> ListByTenantAndTypeAsync(TenantId tenantId, PrincipalType type, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Principal>>(Principals.Where(principal => principal.TenantId == tenantId && principal.Type == type).ToList());
    }

    private sealed class InMemoryMemberships : IProjectMembershipRepository
    {
        public List<ProjectMembership> Memberships { get; } = [];

        public Task AddAsync(ProjectMembership membership, CancellationToken ct = default)
        {
            Memberships.Add(membership);
            return Task.CompletedTask;
        }

        public Task<ProjectMembership?> GetByIdAsync(TenantId tenantId, ProjectMembershipId id, CancellationToken ct = default) =>
            Task.FromResult(Memberships.FirstOrDefault(membership => membership.TenantId == tenantId && membership.Id == id));

        public Task<IReadOnlyList<ProjectMembership>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProjectMembership>>(Memberships.Where(membership => membership.TenantId == tenantId && membership.ProjectId == projectId).ToList());

        public Task<IReadOnlyList<ProjectMembership>> ListByPrincipalAsync(TenantId tenantId, PrincipalId principalId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProjectMembership>>(Memberships.Where(membership => membership.TenantId == tenantId && membership.PrincipalId == principalId).ToList());
    }

    private sealed class InMemoryProjects : IProjectRepository
    {
        public List<Project> Projects { get; } = [];

        public Task AddAsync(Project project, CancellationToken ct = default)
        {
            Projects.Add(project);
            return Task.CompletedTask;
        }

        public Task<Project?> GetByIdAsync(TenantId tenantId, ProjectId id, CancellationToken ct = default) =>
            Task.FromResult(Projects.FirstOrDefault(project => project.TenantId == tenantId && project.Id == id && !project.IsDeleted));

        public Task<IReadOnlyList<Project>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Project>>(Projects.Where(project => project.TenantId == tenantId && !project.IsDeleted).ToList());

        public Task<bool> KeyExistsAsync(TenantId tenantId, string key, CancellationToken ct = default) =>
            Task.FromResult(Projects.Any(project => project.TenantId == tenantId && project.Key == key));
    }

    private sealed class InMemoryAudit : IAuditRepository
    {
        public List<AuditRecord> Records { get; } = [];

        public Task AddAsync(AuditRecord record, CancellationToken ct = default)
        {
            Records.Add(record);
            return Task.CompletedTask;
        }

        public Task<AuditRecord?> GetByIdAsync(TenantId tenantId, AuditRecordId id, CancellationToken ct = default) =>
            Task.FromResult(Records.FirstOrDefault(record => record.TenantId == tenantId && record.Id == id));

        public Task<List<AuditRecord>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) =>
            Task.FromResult(Records.Where(record => record.TenantId == tenantId).ToList());

        public Task<List<AuditRecord>> ListForResourceAsync(TenantId tenantId, string resourceType, string resourceId, CancellationToken ct = default) =>
            Task.FromResult(Records.Where(record => record.TenantId == tenantId && record.ResourceType == resourceType && record.ResourceId == resourceId).ToList());
    }

    private sealed class InMemoryUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
    }
}
