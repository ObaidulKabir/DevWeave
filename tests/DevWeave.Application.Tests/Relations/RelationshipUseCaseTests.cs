using DevWeave.Application.Abstractions;
using DevWeave.Application.Relations;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Application.Tests.Relations;

/// <summary>
/// Exercises the relationship use cases against in-memory fakes, focused on the registry-rule
/// enforcement (BR-007, REL-002/SCH-007, REL-007), cardinality, and the pure bounded BFS traversal
/// (REL-004, REL-005), including the revoked-edge hiding rule.
/// </summary>
public sealed class RelationshipUseCaseTests
{
    private static readonly string[] ImplementsSource = ["design"];
    private static readonly string[] ImplementsTarget = ["implementation"];

    [Fact]
    public async Task BR_007_an_unknown_relation_type_is_rejected()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "references", RelationCardinality.ManyToMany);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var (source, target) = await SeedTwoItemsAsync(fakes, tenant, project);

        var useCase = CreateUseCase(fakes);

        var ex = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, source, target, "does_not_exist", PrincipalId.New()));

        Assert.Equal("unknown-relation-type", ex.Code);
    }

    [Fact]
    public async Task BR_007_a_non_active_relation_type_is_rejected()
    {
        var fakes = CreateFakes();
        var relationType = await SeedRelationTypeAsync(fakes.RelationTypes, "references", RelationCardinality.ManyToMany);
        relationType.Deprecate();
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var (source, target) = await SeedTwoItemsAsync(fakes, tenant, project);

        var useCase = CreateUseCase(fakes);

        var ex = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, source, target, "references", PrincipalId.New()));

        Assert.Equal("relation-type-not-active", ex.Code);
    }

    [Fact]
    public async Task REL_007_a_cross_tenant_target_is_rejected_as_not_found()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "references", RelationCardinality.ManyToMany);
        var tenantA = TenantId.New();
        var tenantB = TenantId.New();
        var project = ProjectId.New();
        var source = await SeedItemAsync(fakes, tenantA, project, "doc");
        var target = await SeedItemAsync(fakes, tenantB, project, "doc");

        var useCase = CreateUseCase(fakes);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            useCase.ExecuteAsync(tenantA, project, source, target, "references", PrincipalId.New()));
    }

    [Fact]
    public async Task REL_007_a_cross_project_edge_is_rejected()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "references", RelationCardinality.ManyToMany);
        var tenant = TenantId.New();
        var projectA = ProjectId.New();
        var projectB = ProjectId.New();
        var source = await SeedItemAsync(fakes, tenant, projectA, "doc");
        var target = await SeedItemAsync(fakes, tenant, projectB, "doc");

        var useCase = CreateUseCase(fakes);

        await Assert.ThrowsAsync<CrossProjectReferenceException>(() =>
            useCase.ExecuteAsync(tenant, projectA, source, target, "references", PrincipalId.New()));
    }

    [Fact]
    public async Task REL_002_SCH_007_an_endpoint_type_mismatch_is_rejected()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(
            fakes.RelationTypes,
            "implements",
            RelationCardinality.ManyToMany,
            ImplementsSource,
            ImplementsTarget);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var source = await SeedItemAsync(fakes, tenant, project, "test");
        var target = await SeedItemAsync(fakes, tenant, project, "implementation");

        var useCase = CreateUseCase(fakes);

        var ex = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, source, target, "implements", PrincipalId.New()));

        Assert.Equal("endpoint-type-not-allowed", ex.Code);
    }

    [Fact]
    public async Task SCH_007_one_to_one_cardinality_rejects_a_second_source_edge()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "links", RelationCardinality.OneToOne);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var a = await SeedItemAsync(fakes, tenant, project, "doc");
        var b = await SeedItemAsync(fakes, tenant, project, "doc");
        var c = await SeedItemAsync(fakes, tenant, project, "doc");

        var useCase = CreateUseCase(fakes);
        await useCase.ExecuteAsync(tenant, project, a, b, "links", PrincipalId.New());

        var ex = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, a, c, "links", PrincipalId.New()));

        Assert.Equal("cardinality-violation", ex.Code);
    }

    [Fact]
    public async Task SCH_007_one_to_many_cardinality_rejects_a_reused_target()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "contains", RelationCardinality.OneToMany);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var parent = await SeedItemAsync(fakes, tenant, project, "doc");
        var other = await SeedItemAsync(fakes, tenant, project, "doc");
        var child = await SeedItemAsync(fakes, tenant, project, "doc");

        var useCase = CreateUseCase(fakes);
        await useCase.ExecuteAsync(tenant, project, parent, child, "contains", PrincipalId.New());

        // A different source targeting the same child is rejected because the target can only be used once.
        var ex = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, other, child, "contains", PrincipalId.New()));

        Assert.Equal("cardinality-violation", ex.Code);
    }

    [Fact]
    public async Task REL_004_REL_005_traversal_returns_ordered_explainable_paths_bounded_by_depth()
    {
        var fakes = CreateFakes();
        var tenant = TenantId.New();
        var project = ProjectId.New();

        var r = await SeedItemAsync(fakes, tenant, project, "doc");
        var d = await SeedItemAsync(fakes, tenant, project, "doc");
        var i = await SeedItemAsync(fakes, tenant, project, "doc");
        var t = await SeedItemAsync(fakes, tenant, project, "doc");

        await AddEdgeAsync(fakes, tenant, r, d);
        await AddEdgeAsync(fakes, tenant, d, i);
        await AddEdgeAsync(fakes, tenant, d, t);
        await AddEdgeAsync(fakes, tenant, i, t);

        var traverse = CreateTraversal(fakes);

        var depthOne = await traverse.ExecuteAsync(tenant, r, PrincipalId.New(), TraversalDirection.Outgoing, 1, 100);
        Assert.Single(depthOne.Paths);
        Assert.Equal(d, depthOne.Paths[0].EndItemId);

        var depthTwo = await traverse.ExecuteAsync(tenant, r, PrincipalId.New(), TraversalDirection.Outgoing, 2, 100);
        Assert.Equal(3, depthTwo.Paths.Count);
        Assert.False(depthTwo.Truncated);

        // The depth-3 path is fully explainable as an ordered edge chain (REL-005).
        var depthThree = await traverse.ExecuteAsync(tenant, r, PrincipalId.New(), TraversalDirection.Outgoing, 3, 100);
        Assert.Equal(4, depthThree.Paths.Count);

        var chain = depthThree.Paths.Single(p => p.Depth == 3 && p.EndItemId == t);
        Assert.Equal(r, chain.StartItemId);
        Assert.Equal(3, chain.Edges.Count);
        Assert.Equal((r, d), (chain.Edges[0].FromItemId, chain.Edges[0].ToItemId));
        Assert.Equal((d, i), (chain.Edges[1].FromItemId, chain.Edges[1].ToItemId));
        Assert.Equal((i, t), (chain.Edges[2].FromItemId, chain.Edges[2].ToItemId));
        Assert.All(chain.Edges, e => Assert.Equal("references", e.RelationTypeCode));
    }

    [Fact]
    public async Task REL_004_traversal_enforces_the_result_limit_and_reports_truncation()
    {
        var fakes = CreateFakes();
        var tenant = TenantId.New();
        var project = ProjectId.New();

        var r = await SeedItemAsync(fakes, tenant, project, "doc");
        var d = await SeedItemAsync(fakes, tenant, project, "doc");
        var i = await SeedItemAsync(fakes, tenant, project, "doc");
        var t = await SeedItemAsync(fakes, tenant, project, "doc");

        await AddEdgeAsync(fakes, tenant, r, d);
        await AddEdgeAsync(fakes, tenant, d, i);
        await AddEdgeAsync(fakes, tenant, d, t);
        await AddEdgeAsync(fakes, tenant, i, t);

        var traverse = CreateTraversal(fakes);
        var limited = await traverse.ExecuteAsync(tenant, r, PrincipalId.New(), TraversalDirection.Outgoing, 3, 2);

        Assert.Equal(2, limited.Paths.Count);
        Assert.True(limited.Truncated);
    }

    [Fact]
    public async Task incoming_traversal_walks_edges_in_reverse()
    {
        var fakes = CreateFakes();
        var tenant = TenantId.New();
        var project = ProjectId.New();

        var r = await SeedItemAsync(fakes, tenant, project, "doc");
        var d = await SeedItemAsync(fakes, tenant, project, "doc");

        await AddEdgeAsync(fakes, tenant, r, d);

        var traverse = CreateTraversal(fakes);
        var result = await traverse.ExecuteAsync(tenant, d, PrincipalId.New(), TraversalDirection.Incoming, 2, 100);

        var path = Assert.Single(result.Paths);
        Assert.Equal(r, path.EndItemId);
        var edge = Assert.Single(path.Edges);
        Assert.Equal((d, r), (edge.FromItemId, edge.ToItemId));
    }

    [Fact]
    public async Task revoke_hides_the_revoked_edge_from_traversal()
    {
        var fakes = CreateFakes();
        var tenant = TenantId.New();
        var project = ProjectId.New();

        var r = await SeedItemAsync(fakes, tenant, project, "doc");
        var d = await SeedItemAsync(fakes, tenant, project, "doc");
        var relationship = await AddEdgeAsync(fakes, tenant, r, d);

        await new RevokeRelationship(fakes.Relationships, fakes.Memberships, fakes.Audit, fakes.UnitOfWork)
            .ExecuteAsync(tenant, relationship.Id, PrincipalId.New(), "No longer needed");
        Assert.Single(fakes.Audit.Records);

        var traverse = CreateTraversal(fakes);
        Assert.Empty((await traverse.ExecuteAsync(
            tenant,
            r,
            PrincipalId.New(),
            TraversalDirection.Outgoing,
            3,
            10)).Paths);
    }

    [Fact]
    public async Task relationship_reads_require_both_endpoints_to_be_visible()
    {
        var fakes = CreateFakes();
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var actor = PrincipalId.New();
        var visible = await SeedItemAsync(fakes, tenant, project, "doc");
        var hidden = await SeedItemAsync(
            fakes,
            tenant,
            project,
            "doc",
            Classification.Restricted);
        var relationship = await AddEdgeAsync(fakes, tenant, visible, hidden);
        var authorization = CreateReadAuthorization(fakes);

        var projectEdges = await new ListRelationshipsForProject(fakes.Relationships, authorization)
            .ExecuteAsync(tenant, project, actor);
        Assert.Empty(projectEdges);

        var itemEdges = await new ListRelationshipsForItem(fakes.Relationships, authorization)
            .ExecuteAsync(tenant, visible, actor);
        Assert.Empty(itemEdges);

        var fetched = await new GetRelationship(fakes.Relationships, authorization)
            .ExecuteAsync(tenant, relationship.Id, actor);
        Assert.Null(fetched);

        var traversal = await new TraverseRelationships(fakes.Relationships, authorization)
            .ExecuteAsync(tenant, visible, actor, TraversalDirection.Outgoing, 2, 10);
        Assert.Empty(traversal.Paths);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new TraverseRelationships(fakes.Relationships, authorization)
                .ExecuteAsync(tenant, hidden, actor, TraversalDirection.Outgoing, 2, 10));
    }

    [Fact]
    public async Task register_relation_type_rejects_duplicate_codes_and_deprecate_hides_from_active_list()
    {
        var fakes = CreateFakes();
        var register = new RegisterRelationType(fakes.RelationTypes, fakes.UnitOfWork);

        var type = await register.ExecuteAsync("custom", "Custom", null, null, RelationDirection.Forward, RelationCardinality.ManyToMany);
        Assert.True(type.IsActive);

        await Assert.ThrowsAsync<ConflictException>(() =>
            register.ExecuteAsync("custom", "Another", null, null, RelationDirection.Forward, RelationCardinality.ManyToMany));

        await new DeprecateRelationType(fakes.RelationTypes, fakes.UnitOfWork).ExecuteAsync(type.Id);

        Assert.Empty(await new ListRelationTypes(fakes.RelationTypes).ExecuteAsync());
    }

    [Fact]
    public async Task The_same_relationship_is_recorded_once_until_it_is_removed()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "references", RelationCardinality.ManyToMany);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var (a, b) = await SeedTwoItemsAsync(fakes, tenant, project);
        var useCase = CreateUseCase(fakes);
        var first = await useCase.ExecuteAsync(tenant, project, a, b, "references", PrincipalId.New());

        var again = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, a, b, "references", PrincipalId.New()));
        Assert.Equal("duplicate-relationship", again.Code);
        Assert.True(again.IsConflict);
        Assert.Contains(first.Id.Value.ToString(), again.Message);

        // The other way round says something else.
        await useCase.ExecuteAsync(tenant, project, b, a, "references", PrincipalId.New());
        first.Revoke();
        await useCase.ExecuteAsync(tenant, project, a, b, "references", PrincipalId.New());
    }

    [Fact]
    public async Task A_relation_that_reads_the_same_from_both_ends_is_not_recorded_twice_the_other_way_round()
    {
        var fakes = CreateFakes();
        await fakes.RelationTypes.AddAsync(RelationType.Create("conflicts_with", "Conflicts With", direction: RelationDirection.Bidirectional));
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var (a, b) = await SeedTwoItemsAsync(fakes, tenant, project);
        var useCase = CreateUseCase(fakes);
        await useCase.ExecuteAsync(tenant, project, a, b, "conflicts_with", PrincipalId.New());

        var ex = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, b, a, "conflicts_with", PrincipalId.New()));

        Assert.Equal("duplicate-relationship", ex.Code);
    }

    [Fact]
    public async Task Two_entities_can_be_linked_in_more_than_one_way_and_to_themselves()
    {
        var fakes = CreateFakes();
        await fakes.RelationTypes.AddAsync(RelationType.Create("associates_with", "Associates With", direction: RelationDirection.Bidirectional));
        await SeedRelationTypeAsync(fakes.RelationTypes, "depends_on", RelationCardinality.ManyToMany);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var (order, address) = await SeedTwoItemsAsync(fakes, tenant, project);
        var useCase = CreateUseCase(fakes);

        Task<Relationship> LinkAsync(string role) => useCase.ExecuteAsync(tenant, project, order, address, "associates_with", PrincipalId.New(),
            details: $$"""{"targetRole":"{{role}}"}""");
        await LinkAsync("delivery address");
        await LinkAsync("billing address");
        Assert.Equal("duplicate-relationship", (await Assert.ThrowsAsync<RelationTypeMismatchException>(() => LinkAsync("billing address"))).Code);

        await useCase.ExecuteAsync(tenant, project, order, order, "associates_with", PrincipalId.New());
        var itself = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, order, order, "depends_on", PrincipalId.New()));
        Assert.Equal("self-relationship", itself.Code);
        Assert.False(itself.IsConflict);
    }

    [Fact]
    public async Task Correcting_a_relationship_ends_the_old_one_and_keeps_it_readable()
    {
        var fakes = CreateFakes();
        await SeedRelationTypeAsync(fakes.RelationTypes, "references", RelationCardinality.ManyToMany);
        await SeedRelationTypeAsync(fakes.RelationTypes, "depends_on", RelationCardinality.ManyToMany);
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var (a, b) = await SeedTwoItemsAsync(fakes, tenant, project);
        var other = await SeedItemAsync(fakes, tenant, project, "doc");
        var useCase = CreateUseCase(fakes);
        var vague = await useCase.ExecuteAsync(tenant, project, a, b, "references", PrincipalId.New());

        // The correction can change what the relation is and which way it reads, but not which two items it is about.
        var elsewhere = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, a, other, "depends_on", PrincipalId.New(), replaces: vague.Id));
        Assert.Equal("replaces-other-items", elsewhere.Code);
        var precise = await useCase.ExecuteAsync(tenant, project, b, a, "depends_on", PrincipalId.New(),
            details: """{"strength":"blocks"}""", replaces: vague.Id);

        Assert.Equal(RelationshipStatus.Revoked, vague.Status);
        Assert.Equal(RelationshipStatus.Active, precise.Status);
        Assert.Contains(precise.Id.Value.ToString(), Assert.Single(fakes.Audit.Records).MetadataJson);

        var unchanged = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, b, a, "depends_on", PrincipalId.New(), details: """{ "strength": "blocks" }""", replaces: precise.Id));
        Assert.Equal("nothing-to-change", unchanged.Code);
        var ended = await Assert.ThrowsAsync<RelationTypeMismatchException>(() =>
            useCase.ExecuteAsync(tenant, project, a, b, "references", PrincipalId.New(), replaces: vague.Id));
        Assert.Equal("replaced-relationship-revoked", ended.Code);
    }

    [Theory]
    [InlineData("uses", """{"speed":"fast"}""", "details.speed", "purpose, protocol, mode")]
    [InlineData("references", """{"mode":"async"}""", "details.mode", "has no details")]
    [InlineData("uses", """["async"]""", "details", "JSON object")]
    [InlineData("uses", "async", "details", "JSON object")]
    public void A_detail_the_relation_does_not_have_is_refused_with_what_it_could_be(string code, string details, string path, string message)
    {
        var issue = Assert.Single(Assert.Throws<PayloadValidationException>(() => CreateRules(CreateFakes()).CleanDetails(code, details)).Issues);

        Assert.Equal(path, issue.Path);
        Assert.Contains(message, issue.Message);
    }

    [Fact]
    public void Details_that_were_left_empty_are_not_stored()
    {
        var rules = CreateRules(CreateFakes());

        Assert.Equal("""{"mode":"async"}""", rules.CleanDetails("uses", """{"mode":"async","protocol":" ","purpose":null}"""));
        Assert.Null(rules.CleanDetails("writes", """{"operations":[]}"""));
        Assert.Null(rules.CleanDetails("references", "{}"));
        Assert.Null(rules.CleanDetails("references", "null"));
        Assert.Null(rules.CleanDetails("uses", null));
    }

    private static Fakes CreateFakes() => new();

    private static CreateRelationship CreateUseCase(Fakes fakes) =>
        new(fakes.Relationships, CreateRules(fakes), fakes.Memberships, fakes.Audit, fakes.UnitOfWork);

    private static RelationshipRules CreateRules(Fakes fakes) =>
        new(fakes.Relationships, fakes.RelationTypes, fakes.Items, new AcceptingValidator(), new AllowingInspector());

    private static TraverseRelationships CreateTraversal(Fakes fakes) =>
        new(fakes.Relationships, CreateReadAuthorization(fakes));

    private static RelationshipReadAuthorization CreateReadAuthorization(Fakes fakes) =>
        new(fakes.Memberships, fakes.TenantMemberships, fakes.Items);

    private static async Task<RelationType> SeedRelationTypeAsync(
        InMemoryRelationTypeRepository repository,
        string code,
        RelationCardinality cardinality,
        IReadOnlyCollection<string>? allowedSource = null,
        IReadOnlyCollection<string>? allowedTarget = null)
    {
        var type = RelationType.Create(code, code, allowedSource, allowedTarget, RelationDirection.Forward, cardinality);
        await repository.AddAsync(type);
        return type;
    }

    private static async Task<(KnowledgeItemId Source, KnowledgeItemId Target)> SeedTwoItemsAsync(
        Fakes fakes, TenantId tenantId, ProjectId projectId)
    {
        var source = await SeedItemAsync(fakes, tenantId, projectId, "doc");
        var target = await SeedItemAsync(fakes, tenantId, projectId, "doc");
        return (source, target);
    }

    private static async Task<KnowledgeItemId> SeedItemAsync(
        Fakes fakes,
        TenantId tenantId,
        ProjectId projectId,
        string typeId,
        Classification classification = Classification.Internal)
    {
        var item = KnowledgeItem.Create(
            tenantId,
            projectId,
            Guid.NewGuid().ToString("N"),
            "Item",
            classification,
            RepresentationKind.Text,
            typeId,
            "1.0",
            PrincipalId.New());

        await fakes.Items.AddAsync(item);
        return item.Id;
    }

    private static async Task<Relationship> AddEdgeAsync(Fakes fakes, TenantId tenantId, KnowledgeItemId source, KnowledgeItemId target)
    {
        var sourceItem = await fakes.Items.GetByIdAsync(tenantId, source)
            ?? throw new InvalidOperationException($"Source item '{source}' was not found.");
        var relationship = Relationship.Create(tenantId, sourceItem.ProjectId, source, target, "references", PrincipalId.New());
        await fakes.Relationships.AddAsync(relationship);
        return relationship;
    }

    private sealed class Fakes
    {
        public InMemoryRelationshipRepository Relationships { get; } = new();
        public InMemoryRelationTypeRepository RelationTypes { get; } = new();
        public InMemoryKnowledgeItemRepository Items { get; } = new();
        public InMemoryUnitOfWork UnitOfWork { get; } = new();
        public RecordingAudit Audit { get; } = new();
        public MemberOfEveryItemProject Memberships => new(Items);
        public IMembershipRepository TenantMemberships { get; } = new NoTenantMemberships();
    }

    /// <summary>The integration tests check details against the real JSON Schema validator.</summary>
    private sealed class AcceptingValidator : IPayloadValidator
    {
        public IReadOnlyList<DevWeave.Domain.Schema.SchemaValidationIssue> Validate(string contentJson, string schemaJson) => [];
    }

    private sealed class AllowingInspector : IContentInspector
    {
        public Task<ContentInspectionResult> InspectAsync(string fileName, string mediaType, byte[] content, CancellationToken ct = default) =>
            Task.FromResult(new ContentInspectionResult(ContentVerdict.Allow, []));
    }

    private sealed class NoTenantMemberships : IMembershipRepository
    {
        public Task AddAsync(Membership membership, CancellationToken ct = default) => Task.CompletedTask;

        public Task<Membership?> GetByIdAsync(
            TenantId tenantId,
            MembershipId id,
            CancellationToken ct = default) =>
            Task.FromResult<Membership?>(null);

        public Task<IReadOnlyList<Membership>> ListByTenantAsync(
            TenantId tenantId,
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Membership>>([]);

        public Task<IReadOnlyList<Membership>> ListByPrincipalAsync(
            TenantId tenantId,
            PrincipalId principalId,
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Membership>>([]);
    }

    /// <summary>These tests are about relation rules, not access: any principal edits any project that has items.</summary>
    private sealed class MemberOfEveryItemProject(InMemoryKnowledgeItemRepository items) : IProjectMembershipRepository
    {
        public Task AddAsync(ProjectMembership membership, CancellationToken ct = default) => Task.CompletedTask;

        public Task<ProjectMembership?> GetByIdAsync(TenantId tenantId, ProjectMembershipId id, CancellationToken ct = default) =>
            Task.FromResult<ProjectMembership?>(null);

        public Task<IReadOnlyList<ProjectMembership>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProjectMembership>>([]);

        public Task<IReadOnlyList<ProjectMembership>> ListByPrincipalAsync(TenantId tenantId, PrincipalId principalId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProjectMembership>>(items.Items
                .Where(i => i.TenantId == tenantId)
                .Select(i => i.ProjectId)
                .Distinct()
                .Select(p => ProjectMembership.Grant(tenantId, p, principalId, ProjectRole.Member))
                .ToList());
    }

    private sealed class RecordingAudit : IAuditRepository
    {
        public List<DevWeave.Domain.Audit.AuditRecord> Records { get; } = [];

        public Task AddAsync(DevWeave.Domain.Audit.AuditRecord record, CancellationToken ct = default)
        {
            Records.Add(record);
            return Task.CompletedTask;
        }

        public Task<DevWeave.Domain.Audit.AuditRecord?> GetByIdAsync(TenantId tenantId, DevWeave.Domain.Audit.AuditRecordId id, CancellationToken ct = default) =>
            Task.FromResult(Records.FirstOrDefault(r => r.Id == id));

        public Task<List<DevWeave.Domain.Audit.AuditRecord>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) =>
            Task.FromResult(Records.ToList());

        public Task<List<DevWeave.Domain.Audit.AuditRecord>> ListForResourceAsync(TenantId tenantId, string resourceType, string resourceId, CancellationToken ct = default) =>
            Task.FromResult(Records.Where(r => r.ResourceType == resourceType && r.ResourceId == resourceId).ToList());
    }

    private sealed class InMemoryRelationTypeRepository : IRelationTypeRepository
    {
        public List<RelationType> Types { get; } = new();

        public Task AddAsync(RelationType relationType, CancellationToken ct = default)
        {
            Types.Add(relationType);
            return Task.CompletedTask;
        }

        public Task<RelationType?> GetByCodeAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(Types.FirstOrDefault(t => t.Code == code));

        public Task<RelationType?> GetByIdAsync(RelationTypeId id, CancellationToken ct = default) =>
            Task.FromResult(Types.FirstOrDefault(t => t.Id == id));

        public Task<IReadOnlyList<RelationType>> ListActiveAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RelationType>>(Types.Where(t => t.IsActive).ToList());
    }

    private sealed class InMemoryRelationshipRepository : IRelationshipRepository
    {
        public List<Relationship> Relationships { get; } = new();

        public Task AddAsync(Relationship relationship, CancellationToken ct = default)
        {
            Relationships.Add(relationship);
            return Task.CompletedTask;
        }

        public Task<Relationship?> GetByIdAsync(TenantId tenantId, RelationshipId id, CancellationToken ct = default) =>
            Task.FromResult(Relationships.FirstOrDefault(r => r.TenantId == tenantId && r.Id == id));

        public Task<IReadOnlyList<Relationship>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Relationship>>(
                Relationships.Where(r => r.TenantId == tenantId && r.ProjectId == projectId).ToList());

        public Task<IReadOnlyList<Relationship>> ListOutgoingAsync(TenantId tenantId, KnowledgeItemId itemId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Relationship>>(
                Relationships.Where(r => r.TenantId == tenantId && r.SourceItemId == itemId).ToList());

        public Task<IReadOnlyList<Relationship>> ListIncomingAsync(TenantId tenantId, KnowledgeItemId itemId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Relationship>>(
                Relationships.Where(r => r.TenantId == tenantId && r.TargetItemId == itemId).ToList());
    }

    private sealed class InMemoryKnowledgeItemRepository : IKnowledgeItemRepository
    {
        public List<KnowledgeItem> Items { get; } = new();

        public Task AddAsync(KnowledgeItem item, CancellationToken ct = default)
        {
            Items.Add(item);
            return Task.CompletedTask;
        }

        public Task<KnowledgeItem?> GetByIdAsync(TenantId tenantId, KnowledgeItemId id, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(i => i.TenantId == tenantId && i.Id == id));

        public Task<IReadOnlyList<KnowledgeItem>> ListByProjectAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<KnowledgeItem>>(
                Items.Where(i => i.TenantId == tenantId && i.ProjectId == projectId).ToList());

        public Task<IReadOnlyList<KnowledgeItem>> ListByTenantAsync(TenantId tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<KnowledgeItem>>(Items.Where(i => i.TenantId == tenantId).ToList());

        public Task<bool> KeyExistsAsync(TenantId tenantId, ProjectId projectId, string key, CancellationToken ct = default) =>
            Task.FromResult(Items.Any(i => i.TenantId == tenantId && i.ProjectId == projectId && i.Key == key));
    }

    private sealed class InMemoryUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(0);
    }
}