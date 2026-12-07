using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevWeave.Application.Abstractions;
using DevWeave.Contracts.Identity.V1;
using DevWeave.Contracts.Knowledge.V1;
using DevWeave.Contracts.Lifecycle.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Contracts.Relations.V1;
using DevWeave.Contracts.Schema.V1;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Proves the relationships surface (SRS REL-001..REL-005, REL-007, SCH-007, BR-007) end-to-end
/// against a real database: exactly 11 canonical relation types are seeded and discoverable, an
/// unknown type is rejected with 422, a cross-project edge conflicts with 409, traversal returns
/// explainable ordered paths bounded by depth, and every read path never discloses a cross-tenant
/// relationship (negative disclosure).
/// </summary>
public sealed class RelationshipIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    private readonly IdentityTestFactory _factory;
    private readonly HttpClient _client;

    public RelationshipIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task REL_003_the_11_canonical_relation_types_are_seeded_and_discoverable()
    {
        var types = await ListRelationTypesAsync();

        // The eleven the SRS mandates are among the platform's relations, which are listed in the catalogue's order.
        Assert.Empty(RelationTypeCodes.Canonical.Except(types.Select(t => t.Code), StringComparer.Ordinal));
        Assert.Equal(RelationCatalogue.All.Select(r => r.Code), types.Select(t => t.Code));
        Assert.All(types, t =>
        {
            Assert.Equal(RelationTypeStatus.Active, t.Status);
            Assert.Equal(t.Code is "conflicts_with" or "associates_with" ? RelationDirection.Bidirectional : RelationDirection.Forward, t.Direction);
            Assert.False(string.IsNullOrWhiteSpace(t.Meaning));
            Assert.False(string.IsNullOrWhiteSpace(t.Group));
            Assert.Equal(t.Code is not ("approved_by" or "generated_by"), t.Offered);
            Assert.Equal(RelationCardinality.ManyToMany, t.Cardinality);
            Assert.False(string.IsNullOrWhiteSpace(t.Phrase));
            Assert.False(string.IsNullOrWhiteSpace(t.InversePhrase));
        });

        var satisfies = Assert.Single(types, t => t.Code == "satisfies");
        Assert.Equal("satisfies", satisfies.Phrase);
        Assert.Equal("is satisfied by", satisfies.InversePhrase);
        Assert.Contains("architecture.decision", satisfies.AllowedSourceTypeIds);
        Assert.Contains("requirements.functional", satisfies.AllowedTargetTypeIds);
        Assert.Empty(Assert.Single(types, t => t.Code == "references").AllowedSourceTypeIds);
    }

    [Fact]
    public async Task BR_007_an_unknown_relation_type_is_rejected_with_422()
    {
        var tenant = await CreateTenantAsync("Alpha Corp");
        var principal = await CreatePrincipalAsync(tenant.Id, "a@alphacorp.com", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "agile", "Agile", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "shop-api", profile.Id, principal.Id);
        var source = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "architecture", principal.Id);
        var target = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "implementation", principal.Id);

        var response = await TryCreateRelationshipAsync(
            tenant.Id, project.Id, source.Id, target.Id, "does_not_exist", principal.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<RelationshipError>(JsonOptions))!;
        Assert.Equal("unknown-relation-type", body.Code);
    }

    [Fact]
    public async Task REL_002_endpoint_type_allowlists_reject_disallowed_satisfies_edges()
    {
        var tenant = await CreateTenantAsync("Alpha Corp");
        var principal = await CreatePrincipalAsync(tenant.Id, "a@alphacorp.com", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "agile", "Agile", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "shop-api", profile.Id, principal.Id);
        // architecture.mmd is outside the satisfies Appendix B allowlists.
        var source = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "architecture", principal.Id);
        var target = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "requirement", principal.Id);

        var response = await TryCreateRelationshipAsync(
            tenant.Id, project.Id, source.Id, target.Id, "satisfies", principal.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<RelationshipError>(JsonOptions))!;
        Assert.Equal("endpoint-type-not-allowed", body.Code);
    }

    [Fact]
    public async Task A_person_connects_two_items_with_details_and_can_correct_what_was_said()
    {
        var tenant = await CreateTenantAsync("Alpha Corp");
        var principal = await CreatePrincipalAsync(tenant.Id, "a@alphacorp.com", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "agile", "Agile", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "shop-api", profile.Id, principal.Id);
        var source = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "architecture", principal.Id);
        var target = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "implementation", principal.Id);
        using var client = _factory.CreateAuthenticatedHumanClient(tenant.Id, principal.Id);
        Task<HttpResponseMessage> ConnectAsync(object? details, string? rationale = null, Guid? replaces = null) => client.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/projects/{project.Id}/relationships",
            new { sourceItemId = source.Id, targetItemId = target.Id, relationTypeCode = "depends_on", createdBy = principal.Id, rationale, details, replacesRelationshipId = replaces },
            JsonOptions);

        // Studio draws the form from the fields the relation lists, and any other field or value is refused.
        var fields = Assert.Single(await ListRelationTypesAsync(), t => t.Code == "depends_on").Details!;
        var strength = Assert.Single(fields.Cast<JsonElement>());
        Assert.Equal("strength", strength.GetProperty("name").GetString());
        Assert.Equal("choice", strength.GetProperty("input").GetString());
        using (var wrong = await ConnectAsync(new { strength = "very" }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
            var error = (await wrong.Content.ReadFromJsonAsync<RelationshipError>(JsonOptions))!;
            Assert.Equal("invalid-details", error.Code);
            Assert.Equal("details.strength: Must be one of: blocks, needs, prefers.", error.Message);
        }

        RelationshipResponse first;
        using (var created = await ConnectAsync(new { strength = "needs" }, "It is built on it."))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            first = (await created.Content.ReadFromJsonAsync<RelationshipResponse>(JsonOptions))!;
            Assert.Equal("needs", first.Details!.Value.GetProperty("strength").GetString());
        }
        using (var twice = await ConnectAsync(null))
        {
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            Assert.Equal("duplicate-relationship", (await twice.Content.ReadFromJsonAsync<RelationshipError>(JsonOptions))!.Code);
        }

        using var corrected = await ConnectAsync(new { strength = "blocks" }, "It is built on it.", first.Id);
        Assert.Equal(HttpStatusCode.Created, corrected.StatusCode);
        var edges = await ListRelationshipsForProjectAsync(tenant.Id, project.Id, principal.Id);
        Assert.Equal(RelationshipStatus.Revoked, Assert.Single(edges, r => r.Id == first.Id).Status);
        var current = Assert.Single(edges, r => r.Status == RelationshipStatus.Active);
        Assert.Equal("blocks", current.Details!.Value.GetProperty("strength").GetString());
        Assert.Equal("It is built on it.", current.Rationale);
    }

    [Fact]
    public async Task REL_007_a_cross_project_relationship_is_rejected_with_409()
    {
        var tenant = await CreateTenantAsync("Alpha Corp");
        var principal = await CreatePrincipalAsync(tenant.Id, "a@alphacorp.com", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "agile", "Agile", "1.0");
        var projectA = await CreateProjectAsync(tenant.Id, "shop-api-a", profile.Id, principal.Id);
        var projectB = await CreateProjectAsync(tenant.Id, "shop-api-b", profile.Id, principal.Id);
        var source = await CreateKnowledgeItemAsync(tenant.Id, projectA.Id, "architecture", principal.Id);
        var target = await CreateKnowledgeItemAsync(tenant.Id, projectB.Id, "implementation", principal.Id);

        var response = await TryCreateRelationshipAsync(
            tenant.Id, projectA.Id, source.Id, target.Id, "references", principal.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<RelationshipError>(JsonOptions))!;
        Assert.Equal(CrossProjectReferenceException.Code, body.Code);
    }

    [Fact]
    public async Task REL_004_REL_005_traversal_returns_explainable_paths_bounded_by_depth()
    {
        var tenant = await CreateTenantAsync("Alpha Corp");
        var principal = await CreatePrincipalAsync(tenant.Id, "a@alphacorp.com", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "agile", "Agile", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "shop-api", profile.Id, principal.Id);

        var r = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "requirement", principal.Id);
        var d = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "design", principal.Id);
        var i = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "implementation", principal.Id);

        await CreateRelationshipAsync(tenant.Id, project.Id, r.Id, d.Id, "references", principal.Id);
        await CreateRelationshipAsync(tenant.Id, project.Id, d.Id, i.Id, "references", principal.Id);

        var result = await TraverseAsync(
            tenant.Id,
            r.Id,
            principal.Id,
            TraversalDirection.Outgoing,
            2,
            100);

        Assert.False(result.Truncated);
        Assert.Equal(2, result.Paths.Count);

        var oneHop = Assert.Single(result.Paths, p => p.Depth == 1);
        Assert.Equal(d.Id, oneHop.EndItemId);
        var oneEdge = Assert.Single(oneHop.Edges);
        Assert.Equal((r.Id, d.Id), (oneEdge.FromItemId, oneEdge.ToItemId));

        var twoHop = Assert.Single(result.Paths, p => p.Depth == 2);
        Assert.Equal(i.Id, twoHop.EndItemId);
        Assert.Equal(2, twoHop.Edges.Count);
        Assert.Equal((r.Id, d.Id), (twoHop.Edges[0].FromItemId, twoHop.Edges[0].ToItemId));
        Assert.Equal((d.Id, i.Id), (twoHop.Edges[1].FromItemId, twoHop.Edges[1].ToItemId));
        Assert.All(twoHop.Edges, e => Assert.Equal("references", e.RelationTypeCode));
    }

    [Fact]
    public async Task relationship_reads_never_disclose_cross_tenant_data()
    {
        var alpha = await CreateTenantAsync("Alpha Corp");
        var beta = await CreateTenantAsync("Beta Corp");

        var principalA = await CreatePrincipalAsync(alpha.Id, "a@alphacorp.com", PrincipalType.Human);
        var principalB = await CreatePrincipalAsync(beta.Id, "b@betacorp.com", PrincipalType.Human);

        var profileA = await CreateLifecycleProfileAsync(alpha.Id, "agile", "Agile", "1.0");
        var profileB = await CreateLifecycleProfileAsync(beta.Id, "agile", "Agile", "1.0");

        var projectA = await CreateProjectAsync(alpha.Id, "shop-api", profileA.Id, principalA.Id);
        var projectB = await CreateProjectAsync(beta.Id, "shop-api", profileB.Id, principalB.Id);

        var sourceB = await CreateKnowledgeItemAsync(beta.Id, projectB.Id, "architecture", principalB.Id);
        var targetB = await CreateKnowledgeItemAsync(beta.Id, projectB.Id, "implementation", principalB.Id);
        var edgeB = await CreateRelationshipAsync(beta.Id, projectB.Id, sourceB.Id, targetB.Id, "references", principalB.Id);

        // HTTP read paths must yield zero/404 for tenant A.
        Assert.NotEmpty(await ListRelationshipsForProjectAsync(beta.Id, projectB.Id, principalB.Id));
        Assert.Empty(await ListRelationshipsForProjectAsync(alpha.Id, projectB.Id, principalA.Id));
        Assert.Null(await GetRelationshipAsync(alpha.Id, edgeB.Id, principalA.Id));

        // Repository read paths: negative disclosure across every read method.
        using var scope = _factory.Services.CreateScope();
        var relationships = scope.ServiceProvider.GetRequiredService<IRelationshipRepository>();

        Assert.Null(await relationships.GetByIdAsync(new TenantId(alpha.Id), new RelationshipId(edgeB.Id)));
        Assert.Empty(await relationships.ListByProjectAsync(new TenantId(alpha.Id), new ProjectId(projectB.Id)));
        Assert.Empty(await relationships.ListOutgoingAsync(new TenantId(alpha.Id), new KnowledgeItemId(sourceB.Id)));
        Assert.Empty(await relationships.ListIncomingAsync(new TenantId(alpha.Id), new KnowledgeItemId(targetB.Id)));
    }

    [Fact]
    public async Task relationship_reads_and_traversal_hide_edges_with_a_restricted_endpoint()
    {
        var tenant = await CreateTenantAsync("Classification Corp");
        var owner = await CreatePrincipalAsync(tenant.Id, "owner@classification.test", PrincipalType.Human);
        var member = await CreatePrincipalAsync(tenant.Id, "member@classification.test", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "secure", "Secure", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "classified-project", profile.Id, owner.Id);

        using (var ownerClient = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id))
        {
            using var grant = await ownerClient.PostAsJsonAsync(
                $"/tenants/{tenant.Id}/projects/{project.Id}/members",
                new GrantProjectMembershipRequest(member.Id, ProjectRole.Member),
                JsonOptions);
            grant.EnsureSuccessStatusCode();
        }

        var visible = await CreateKnowledgeItemAsync(
            tenant.Id,
            project.Id,
            "visible-item",
            owner.Id,
            Classification.Internal);
        var hidden = await CreateKnowledgeItemAsync(
            tenant.Id,
            project.Id,
            "hidden-item",
            owner.Id,
            Classification.Restricted);
        var relationship = await CreateRelationshipAsync(
            tenant.Id,
            project.Id,
            visible.Id,
            hidden.Id,
            "references",
            owner.Id);

        Assert.Single(await ListRelationshipsForProjectAsync(tenant.Id, project.Id, owner.Id));
        Assert.Empty(await ListRelationshipsForProjectAsync(tenant.Id, project.Id, member.Id));
        Assert.Empty(await ListRelationshipsForItemAsync(tenant.Id, visible.Id, member.Id));
        Assert.Null(await GetRelationshipAsync(tenant.Id, relationship.Id, member.Id));

        var traversal = await TraverseAsync(
            tenant.Id,
            visible.Id,
            member.Id,
            TraversalDirection.Outgoing,
            2,
            100);
        Assert.Empty(traversal.Paths);

        using var memberClient = _factory.CreateAuthenticatedHumanClient(tenant.Id, member.Id);
        using var hiddenStart = await memberClient.PostAsJsonAsync(
            $"/tenants/{tenant.Id}/knowledge/{hidden.Id}/relationships/traverse",
            new TraverseRelationshipsRequest(TraversalDirection.Outgoing, 2, 100),
            JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, hiddenStart.StatusCode);
    }

    [Fact]
    public async Task Creating_and_revoking_a_relationship_requires_editing_project_membership()
    {
        var tenant = await CreateTenantAsync("Alpha Corp");
        var owner = await CreatePrincipalAsync(tenant.Id, "owner@alphacorp.com", PrincipalType.Human);
        var outsider = await CreatePrincipalAsync(tenant.Id, "outsider@alphacorp.com", PrincipalType.Human);
        var viewer = await CreatePrincipalAsync(tenant.Id, "viewer@alphacorp.com", PrincipalType.Human);
        var profile = await CreateLifecycleProfileAsync(tenant.Id, "agile", "Agile", "1.0");
        var project = await CreateProjectAsync(tenant.Id, "shop-api", profile.Id, owner.Id);

        var source = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "requirement", owner.Id);
        var target = await CreateKnowledgeItemAsync(tenant.Id, project.Id, "design", owner.Id);

        using (var ownerClient = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id))
        {
            using var grant = await ownerClient.PostAsJsonAsync(
                $"/tenants/{tenant.Id}/projects/{project.Id}/members",
                new GrantProjectMembershipRequest(viewer.Id, ProjectRole.Viewer),
                JsonOptions);
            grant.EnsureSuccessStatusCode();
        }

        // Someone with no project membership at all cannot create a relationship in it.
        var outsiderAttempt = await TryCreateRelationshipAsync(
            tenant.Id, project.Id, source.Id, target.Id, "references", outsider.Id);
        Assert.Equal(HttpStatusCode.NotFound, outsiderAttempt.StatusCode);

        // A Viewer can see the project but cannot change its structure.
        var viewerAttempt = await TryCreateRelationshipAsync(
            tenant.Id, project.Id, source.Id, target.Id, "references", viewer.Id);
        Assert.Equal(HttpStatusCode.NotFound, viewerAttempt.StatusCode);

        var relationship = await CreateRelationshipAsync(tenant.Id, project.Id, source.Id, target.Id, "references", owner.Id);

        using (var viewerClient = _factory.CreateAuthenticatedHumanClient(tenant.Id, viewer.Id))
        {
            using var revokeAttempt = await viewerClient.PostAsJsonAsync(
                $"/tenants/{tenant.Id}/relationships/{relationship.Id}/revoke", new { }, JsonOptions);
            Assert.Equal(HttpStatusCode.NotFound, revokeAttempt.StatusCode);
        }

        using (var ownerClient = _factory.CreateAuthenticatedHumanClient(tenant.Id, owner.Id))
        {
            using var revoke = await ownerClient.PostAsJsonAsync(
                $"/tenants/{tenant.Id}/relationships/{relationship.Id}/revoke",
                new { reason = "No longer needed" }, JsonOptions);
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        }
    }

    private async Task<TenantResponse> CreateTenantAsync(string name)
    {
        using var response = await _client.PostAsJsonAsync("/tenants", new CreateTenantRequest(name), JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TenantResponse>(JsonOptions))!;
    }

    private async Task<PrincipalResponse> CreatePrincipalAsync(Guid tenantId, string email, PrincipalType type)
    {
        using var response = await _client.PostAsJsonAsync(
            $"/tenants/{tenantId}/principals",
            new CreatePrincipalRequest(email, type),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PrincipalResponse>(JsonOptions))!;
    }

    private async Task<LifecycleProfileResponse> CreateLifecycleProfileAsync(Guid tenantId, string key, string name, string version)
    {
        using var response = await _client.PostAsJsonAsync(
            $"/tenants/{tenantId}/lifecycle-profiles",
            new CreateLifecycleProfileRequest(key, name, version),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LifecycleProfileResponse>(JsonOptions))!;
    }

    private async Task<ProjectResponse> CreateProjectAsync(Guid tenantId, string key, Guid lifecycleProfileId, Guid createdBy)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, createdBy);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects",
            new CreateProjectRequest("Shop API", key, null, lifecycleProfileId, createdBy),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectResponse>(JsonOptions))!;
    }

    private async Task<KnowledgeItemResponse> CreateKnowledgeItemAsync(
        Guid tenantId,
        Guid projectId,
        string key,
        Guid createdBy,
        Classification classification = Classification.Public)
    {
        await SeedArchitectureSchemaAsync();

        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, createdBy);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/knowledge",
            new CreateKnowledgeItemRequest(
                key,
                "Architecture Overview",
                classification,
                RepresentationKind.Text,
                "architecture.mmd",
                "1.0",
                createdBy),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<KnowledgeItemResponse>(JsonOptions))!;
    }

    private async Task<RelationshipResponse> CreateRelationshipAsync(
        Guid tenantId,
        Guid projectId,
        Guid sourceItemId,
        Guid targetItemId,
        string relationTypeCode,
        Guid createdBy)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, createdBy);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/relationships",
            new CreateRelationshipRequest(sourceItemId, targetItemId, relationTypeCode, createdBy),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RelationshipResponse>(JsonOptions))!;
    }

    private async Task<HttpResponseMessage> TryCreateRelationshipAsync(
        Guid tenantId,
        Guid projectId,
        Guid sourceItemId,
        Guid targetItemId,
        string relationTypeCode,
        Guid createdBy)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, createdBy);
        return await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/projects/{projectId}/relationships",
            new CreateRelationshipRequest(sourceItemId, targetItemId, relationTypeCode, createdBy),
            JsonOptions);
    }

    private async Task<List<RelationTypeResponse>> ListRelationTypesAsync()
    {
        using var response = await _client.GetAsync("/relation-types");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<RelationTypeResponse>>(JsonOptions))!;
    }

    private async Task<List<RelationshipResponse>> ListRelationshipsForProjectAsync(
        Guid tenantId,
        Guid projectId,
        Guid actorId)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, actorId);
        using var response = await client.GetAsync($"/tenants/{tenantId}/projects/{projectId}/relationships");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<RelationshipResponse>>(JsonOptions))!;
    }

    private async Task<RelationshipResponse?> GetRelationshipAsync(
        Guid tenantId,
        Guid relationshipId,
        Guid actorId)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, actorId);
        using var response = await client.GetAsync($"/tenants/{tenantId}/relationships/{relationshipId}");
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RelationshipResponse>(JsonOptions);
    }

    private async Task<List<RelationshipResponse>> ListRelationshipsForItemAsync(
        Guid tenantId,
        Guid itemId,
        Guid actorId)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, actorId);
        using var response = await client.GetAsync(
            $"/tenants/{tenantId}/knowledge/{itemId}/relationships");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<RelationshipResponse>>(JsonOptions))!;
    }

    private async Task<TraversalResponse> TraverseAsync(
        Guid tenantId,
        Guid itemId,
        Guid actorId,
        TraversalDirection direction,
        int maxDepth,
        int maxResults)
    {
        using var client = _factory.CreateAuthenticatedHumanClient(tenantId, actorId);
        using var response = await client.PostAsJsonAsync(
            $"/tenants/{tenantId}/knowledge/{itemId}/relationships/traverse",
            new TraverseRelationshipsRequest(direction, maxDepth, maxResults),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TraversalResponse>(JsonOptions))!;
    }

    private async Task SeedArchitectureSchemaAsync()
    {
        using var listing = await _client.GetAsync("/schemas");
        listing.EnsureSuccessStatusCode();
        var schemas = await listing.Content.ReadFromJsonAsync<List<SchemaResponse>>(JsonOptions);

        var existing = schemas?.FirstOrDefault(s => s.Namespace == "architecture.mmd" && s.Version == "1.0");
        if (existing is not null)
        {
            if (existing.Status != SchemaStatus.Published)
            {
                using var publishExisting = await _client.PostAsync($"/schemas/{existing.Id}/publish", null);
                publishExisting.EnsureSuccessStatusCode();
            }

            return;
        }

        using var response = await _client.PostAsJsonAsync(
            "/schemas",
            new RegisterSchemaRequest("architecture.mmd", "1.0", "platform", "Integration test schema", "{\"type\":\"object\"}"),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<SchemaResponse>(JsonOptions))!;

        using var publish = await _client.PostAsync($"/schemas/{created.Id}/publish", null);
        publish.EnsureSuccessStatusCode();
    }
}
