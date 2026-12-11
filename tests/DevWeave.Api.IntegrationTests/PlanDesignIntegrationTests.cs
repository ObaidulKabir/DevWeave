using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Application.Knowledge;
using DevWeave.Application.Planning;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DevWeave.Api.IntegrationTests;

public sealed class PlanDesignIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;

    public PlanDesignIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
    }

    [Fact]
    public async Task Outline_requires_one_root_one_parent_and_same_project()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        var root = await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        Assert.Equal(seed.Root.Id, root.RootItemId);
        var child = await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id, seed.Root.Id, 0);
        Assert.Equal(root.ItemId, child.ParentItemId);
        await Assert.ThrowsAsync<ConflictException>(() =>
            design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id, null, 0));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.OtherProjectItem.Id, root.ItemId, 0));

        using var client = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        using var response = await client.GetAsync($"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var view = await response.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(2, view!.RootElement.GetProperty("nodes").GetArrayLength());
        Assert.Equal(seed.Root.Id.Value.ToString(), view.RootElement.GetProperty("nodes")[0]
            .GetProperty("itemId").GetString());
    }

    [Fact]
    public async Task Outline_move_reparents_and_rejects_cycles_root_and_non_leaves_on_detach()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();

        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id, seed.Root.Id, 0);

        var sibling = NewItem(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, "sibling");
        db.Add(sibling);
        db.Add(NewRevision(sibling, seed.Owner.Id));
        await db.SaveChangesAsync();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, sibling.Id, seed.Root.Id, 1);

        var moved = await design.MoveAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id, sibling.Id, 0);
        Assert.Equal(sibling.Id, moved.ParentItemId);

        await Assert.ThrowsAsync<ConflictException>(() =>
            design.MoveAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, sibling.Id, seed.Child.Id, 0));
        await Assert.ThrowsAsync<ConflictException>(() =>
            design.MoveAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, sibling.Id, 0));
        await Assert.ThrowsAsync<ConflictException>(() =>
            design.DetachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, sibling.Id));

        await design.DetachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id);
        var remaining = await design.ReadAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id);
        Assert.DoesNotContain(remaining.Nodes, n => n.ItemId == seed.Child.Id);
    }

    [Fact]
    public async Task Links_require_current_reviewed_revision_and_project_ownership()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        await Assert.ThrowsAsync<ConflictException>(() =>
            design.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Work.Id, seed.Root.Id, seed.Root.CurrentRevisionId!));

        using (var approval = _factory.Services.CreateScope())
        {
            var db = approval.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var item = await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id);
            item.Approve();
            await db.SaveChangesAsync();
        }
        using var refreshed = _factory.Services.CreateScope();
        var currentDesign = refreshed.ServiceProvider.GetRequiredService<PlanDesignService>();
        var link = await currentDesign.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
            seed.Work.Id, seed.Root.Id, seed.Root.CurrentRevisionId!);
        Assert.Equal(seed.Root.CurrentRevisionId, link.RevisionId);
        await Assert.ThrowsAsync<ConflictException>(() =>
            currentDesign.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
                seed.Work.Id, seed.Root.Id, seed.Root.CurrentRevisionId!));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            currentDesign.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
                seed.Work.Id, seed.OtherProjectItem.Id, seed.OtherProjectItem.CurrentRevisionId!));
    }

    [Fact]
    public async Task Proposal_needs_independent_human_reviewer_and_matching_reviewed_item()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        var proposal = await design.ProposeAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
            seed.Root.Id, seed.Child.Key, seed.Child.Title, seed.Child.TypeId, "Split the module");
        await Assert.ThrowsAsync<ConflictException>(() =>
            design.DecideAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, proposal.Id, seed.Child.Id));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            design.DecideAsync(seed.Tenant.Id, seed.Project.Id, seed.Editor.Id, proposal.Id, seed.Child.Id));

        using (var approval = _factory.Services.CreateScope())
        {
            var db = approval.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            (await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Child.Id)).Approve();
            await db.SaveChangesAsync();
        }
        // The reviewer decides in a fresh scope, as a real request would: this one loaded the item before it was approved.
        using var deciding = _factory.Services.CreateScope();
        var reviewerDesign = deciding.ServiceProvider.GetRequiredService<PlanDesignService>();
        var accepted = await reviewerDesign.DecideAsync(seed.Tenant.Id, seed.Project.Id, seed.Reviewer.Id,
            proposal.Id, seed.Child.Id);
        Assert.Equal(PlanProposalStatus.Accepted, accepted.Status);
        Assert.Equal(seed.Root.Id, (await reviewerDesign.ReadAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id))
            .Nodes.Single(n => n.ItemId == seed.Child.Id).ParentItemId);
    }

    [Fact]
    public async Task Rejecting_an_expansion_proposal_keeps_the_reviewers_reason_on_the_proposal()
    {
        var seed = await SeedAsync();
        Guid withNote;
        Guid withoutNote;
        using (var scope = _factory.Services.CreateScope())
        {
            var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
            await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            withNote = (await design.ProposeAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
                seed.Root.Id, "first-" + Guid.NewGuid().ToString("N")[..8], "First", "doc.note", "Split the module")).Id.Value;
            withoutNote = (await design.ProposeAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
                seed.Root.Id, "second-" + Guid.NewGuid().ToString("N")[..8], "Second", "doc.note", "Another split")).Id.Value;
        }

        using var reviewer = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Reviewer.Id.Value);
        var planPath = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/plan";

        using var rejectedWithNote = await reviewer.PostAsJsonAsync($"{planPath}/proposals/{withNote}/decide",
            new { acceptedItemId = (Guid?)null, note = "  Out of scope for this release.  " });
        Assert.Equal(HttpStatusCode.OK, rejectedWithNote.StatusCode);
        using var rejectedPlain = await reviewer.PostAsJsonAsync($"{planPath}/proposals/{withoutNote}/decide",
            new { acceptedItemId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, rejectedPlain.StatusCode);

        // The reason is returned by the decision and stays on the proposal when the outline is read later.
        using var outline = await reviewer.GetAsync($"{planPath}/");
        using var doc = await outline.Content.ReadFromJsonAsync<JsonDocument>();
        var proposals = doc!.RootElement.GetProperty("proposals").EnumerateArray().ToList();
        var first = proposals.Single(p => p.GetProperty("id").GetGuid() == withNote);
        Assert.Equal("Rejected", first.GetProperty("status").GetString());
        Assert.Equal("Out of scope for this release.", first.GetProperty("decisionNote").GetString());
        var second = proposals.Single(p => p.GetProperty("id").GetGuid() == withoutNote);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("decisionNote").ValueKind);

        // A note that is too long is refused and the proposal stays open.
        var tooLong = new string('x', 2001);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
            var open = await design.ProposeAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
                seed.Root.Id, "third-" + Guid.NewGuid().ToString("N")[..8], "Third", "doc.note", "Yet another");
            await design.DecideAsync(seed.Tenant.Id, seed.Project.Id, seed.Reviewer.Id, open.Id, null, tooLong);
        });
    }

    [Fact]
    public async Task Proposing_an_expansion_creates_the_matching_draft_which_is_then_reviewed_and_accepted()
    {
        var seed = await SeedAsync();
        var key = "orders-" + Guid.NewGuid().ToString("N")[..6];
        Guid itemId;
        using (var scope = _factory.Services.CreateScope())
        {
            var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
            await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            var result = await design.ProposeWithDraftAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
                seed.Root.Id, key, "Order history", "doc.note", "Let buyers see past orders");

            // One call made both the proposal and an unreviewed draft with the same key, title and type.
            Assert.True(result.Draft.Created);
            Assert.True(result.Draft.HasContent);
            Assert.Equal(key, result.Draft.Item.Key);
            Assert.Equal("Order history", result.Draft.Item.Title);
            Assert.Equal("doc.note", result.Draft.Item.TypeId);
            Assert.Equal(InfoState.Proposed, result.Draft.Item.State);
            Assert.NotEqual(ReviewState.Reviewed, result.Draft.Item.ReviewState);
            itemId = result.Draft.Item.Id.Value;

            // It cannot be accepted until a person has reviewed it.
            await Assert.ThrowsAsync<ConflictException>(() => design.DecideAsync(
                seed.Tenant.Id, seed.Project.Id, seed.Reviewer.Id, result.Proposal.Id, result.Draft.Item.Id));
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var item = await db.KnowledgeItems.SingleAsync(i => i.Id == new KnowledgeItemId(itemId));
            var revision = await db.KnowledgeRevisions.SingleAsync(r => r.KnowledgeItemId == item.Id);
            Assert.Equal("{}", revision.Content);
            item.Approve(revision.Id);
            await db.SaveChangesAsync();

            var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
            var proposal = (await design.ReadAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id)).Proposals.Single(p => p.Key == key);
            var accepted = await design.DecideAsync(seed.Tenant.Id, seed.Project.Id, seed.Reviewer.Id, proposal.Id, item.Id);
            Assert.Equal(PlanProposalStatus.Accepted, accepted.Status);
        }
    }

    [Fact]
    public async Task A_matching_item_is_reused_while_a_clashing_key_or_unknown_type_is_refused_before_anything_is_created()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);

        // An item that already matches key, title and type is reused: nothing new is created.
        var reused = await design.ProposeWithDraftAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
            seed.Root.Id, seed.Child.Key, seed.Child.Title, seed.Child.TypeId, "Split the module");
        Assert.False(reused.Draft.Created);
        Assert.Equal(seed.Child.Id, reused.Draft.Item.Id);

        // The same key with a different title could never be accepted, so the proposal is refused and left no trace.
        await Assert.ThrowsAsync<ConflictException>(() => design.ProposeWithDraftAsync(
            seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, seed.Root.Key, "A different title", "doc.note", "Clash"));

        // A type with no active schema cannot be turned into a draft.
        await Assert.ThrowsAsync<NotFoundException>(() => design.ProposeWithDraftAsync(
            seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, "ghost-" + Guid.NewGuid().ToString("N")[..6],
            "Ghost", "no.such-type", "Not registered"));

        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        Assert.Equal(1, await db.PlanExpansionProposals.CountAsync(p => p.ProjectId == seed.Project.Id));
        Assert.Equal(0, await db.KnowledgeItems.CountAsync(i => i.ProjectId == seed.Project.Id && i.Key.StartsWith("ghost-")));
    }

    [Fact]
    public async Task The_draft_is_seeded_from_the_rationale_for_a_type_with_required_fields()
    {
        var seed = await SeedAsync();
        const string typeId = "requirements.functional";
        using (var prep = _factory.Services.CreateScope())
        {
            var db = prep.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            if (!await db.SchemaDefinitions.AnyAsync(x => x.Namespace == typeId && x.Version == "1.0"))
            {
                var schema = SchemaDefinition.Create(typeId, "1.0", "platform", "Functional requirement",
                    CanonicalKnowledgeCatalogue.SchemaDocuments[typeId]);
                schema.Publish();
                db.Add(schema);
                await db.SaveChangesAsync();
            }
        }

        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        var result = await design.ProposeWithDraftAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
            seed.Root.Id, "fr-" + Guid.NewGuid().ToString("N")[..6], "Reorder", typeId, "Buyers can reorder a past order in one click");

        // The schema needs a description and at least one acceptance criterion; the seed supplies both from the rationale.
        Assert.True(result.Draft.HasContent);
        var db2 = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var revision = await db2.KnowledgeRevisions.SingleAsync(r => r.KnowledgeItemId == result.Draft.Item.Id);
        using var content = JsonDocument.Parse(revision.Content);
        Assert.Equal("Buyers can reorder a past order in one click", content.RootElement.GetProperty("description").GetString());
        var criterion = Assert.Single(content.RootElement.GetProperty("acceptanceCriteria").EnumerateArray());
        Assert.Equal("DRAFT-1", criterion.GetProperty("id").GetString());
    }

    [Fact]
    public async Task Seed_content_for_every_canonical_schema_is_either_valid_or_withheld()
    {
        using var scope = _factory.Services.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IPayloadValidator>();
        var seeded = 0;

        foreach (var (typeId, document) in CanonicalKnowledgeCatalogue.SchemaDocuments)
        {
            var content = SchemaSeedContent.TryBuild(document, "Buyers can reorder a past order in one click");
            if (content is null)
                continue;
            seeded++;
            Assert.True(validator.Validate(content, document).Count == 0, $"Seed content for {typeId} did not satisfy its schema: {content}");
        }

        // Most canonical types are simple enough to seed; the rest are left empty for a person, never seeded wrongly.
        Assert.True(seeded >= CanonicalKnowledgeCatalogue.SchemaDocuments.Count / 2, $"Only {seeded} schemas could be seeded.");
    }

    [Fact]
    public async Task Agent_without_grant_cannot_read_propose_or_attach_and_database_rows_are_tenant_scoped()
    {
        var seed = await SeedAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var agent = Principal.Create(seed.Tenant.Id, $"agent-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
            db.Add(agent);
            db.Add(ProjectMembership.Grant(seed.Tenant.Id, seed.Project.Id, agent.Id, ProjectRole.Member));
            await db.SaveChangesAsync();
            var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
            await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            await Assert.ThrowsAsync<UnauthorizedTenantException>(() =>
                design.ReadAsync(seed.Tenant.Id, seed.Project.Id, agent.Id));
            await Assert.ThrowsAsync<UnauthorizedTenantException>(() =>
                design.ProposeAsync(seed.Tenant.Id, seed.Project.Id, agent.Id, seed.Root.Id,
                    "new", "New", "doc.note", "Expand idea"));
            await Assert.ThrowsAsync<UnauthorizedTenantException>(() =>
                design.AttachAsync(seed.Tenant.Id, seed.Project.Id, agent.Id, seed.Child.Id, seed.Root.Id, 0));
        }

        await using var connection = new NpgsqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using (var role = new NpgsqlCommand("SET ROLE devweave_app", connection))
            await role.ExecuteNonQueryAsync();
        await using (var absent = new NpgsqlCommand("SELECT count(*) FROM plan_outline_nodes", connection))
            Assert.Equal(0L, (long)(await absent.ExecuteScalarAsync())!);
        await using (var tenant = new NpgsqlCommand($"SET app.tenant_id = '{seed.Tenant.Id.Value}'", connection))
            await tenant.ExecuteNonQueryAsync();
        await using (var visible = new NpgsqlCommand("SELECT count(*) FROM plan_outline_nodes", connection))
            Assert.Equal(1L, (long)(await visible.ExecuteScalarAsync())!);
        await using (var other = new NpgsqlCommand($"SET app.tenant_id = '{Guid.NewGuid()}'", connection))
            await other.ExecuteNonQueryAsync();
        await using (var hidden = new NpgsqlCommand("SELECT count(*) FROM plan_outline_nodes", connection))
            Assert.Equal(0L, (long)(await hidden.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Granted_agent_reads_outline_and_submits_proposal_but_cannot_review_it()
    {
        var seed = await SeedAsync();
        Principal agent;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            agent = Principal.Create(seed.Tenant.Id, $"planner-{Guid.NewGuid():N}@example.test", PrincipalType.AiAgent);
            db.Add(agent);
            db.Add(ProjectMembership.Grant(seed.Tenant.Id, seed.Project.Id, agent.Id, ProjectRole.Member));
            db.Add(AgentCredential.Issue(seed.Tenant.Id, agent.Id, "test", "hashed-test-secret", null));
            foreach (var capability in new[] { AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge })
            {
                var grant = AgentGrant.Propose(seed.Tenant.Id, seed.Project.Id, agent.Id, capability,
                    null, Classification.Internal);
                grant.Approve(seed.Owner.Id);
                db.Add(grant);
            }
            await db.SaveChangesAsync();
            (await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id)).Approve();
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<PlanDesignService>()
                .AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        }
        using var client = _factory.CreateAuthenticatedAgentClient(seed.Tenant.Id.Value, agent.Id.Value);
        var url = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/mcp/rpc";
        using var read = await client.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 1, McpMethods.CallTool,
            new { name = "read_plan_outline", arguments = new { } }));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var outline = await read.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(1, McpJson.Payload(outline!.RootElement).GetProperty("nodes").GetArrayLength());

        using var propose = await client.PostAsJsonAsync(url, new JsonRpcRequest("2.0", 2, McpMethods.CallTool,
            new { name = "propose_plan_expansion", arguments = new {
                parentItemId = seed.Root.Id.Value, key = "agent-module", title = "Agent module",
                typeId = "doc.note", rationale = "Break down the user journey" } }));
        using var result = await propose.Content.ReadFromJsonAsync<JsonDocument>();
        var proposalId = McpJson.Payload(result!.RootElement).GetProperty("id").GetGuid();
        using var scopeAfter = _factory.Services.CreateScope();
        var design = scopeAfter.ServiceProvider.GetRequiredService<PlanDesignService>();
        await Assert.ThrowsAsync<UnauthorizedTenantException>(() =>
            design.DecideAsync(seed.Tenant.Id, seed.Project.Id, agent.Id, new(proposalId), null));
    }

    [Fact]
    public async Task Baseline_locks_only_the_current_approved_outline()
    {
        var seed = await SeedAsync();
        var scopeFor = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        var draft = new BaselineDraft("Goal", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "criterion" }, 1);

        // An empty outline cannot be locked.
        using (var empty = _factory.Services.CreateScope())
        {
            var preview = await empty.ServiceProvider.GetRequiredService<PlanLockReview>()
                .PreviewAsync(seed.Tenant.Id, seed.Project.Id);
            Assert.False(preview.CanLock);
            await Assert.ThrowsAsync<ConflictException>(() =>
                empty.ServiceProvider.GetRequiredService<IPlanBaselines>().LockAsync(scopeFor, draft));
        }

        // An attached but unreviewed root blocks the lock and is named in the blockers.
        using (var unreviewed = _factory.Services.CreateScope())
        {
            await unreviewed.ServiceProvider.GetRequiredService<PlanDesignService>()
                .AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        }
        using (var blocked = _factory.Services.CreateScope())
        {
            var preview = await blocked.ServiceProvider.GetRequiredService<PlanLockReview>()
                .PreviewAsync(seed.Tenant.Id, seed.Project.Id);
            Assert.False(preview.CanLock);
            Assert.Equal(seed.Root.Key, Assert.Single(preview.Blockers).Key);
            await Assert.ThrowsAsync<ConflictException>(() =>
                blocked.ServiceProvider.GetRequiredService<IPlanBaselines>().LockAsync(scopeFor, draft));
        }

        using (var approval = _factory.Services.CreateScope())
        {
            var db = approval.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var item = await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id);
            item.Approve(item.CurrentRevisionId!);
            await db.SaveChangesAsync();
        }

        // Once approved, a baseline built from the server's view locks; a caller naming a different
        // revision (the plan moved on since they reviewed it) is refused.
        using var ready = _factory.Services.CreateScope();
        var lockReview = ready.ServiceProvider.GetRequiredService<PlanLockReview>();
        var approved = await lockReview.PreviewAsync(seed.Tenant.Id, seed.Project.Id);
        Assert.True(approved.CanLock);
        Assert.Equal(seed.Root.CurrentRevisionId, Assert.Single(approved.Items).RevisionId);

        var baselines = ready.ServiceProvider.GetRequiredService<IPlanBaselines>();
        await Assert.ThrowsAsync<ConflictException>(() => baselines.LockAsync(scopeFor,
            draft with { ApprovedRevisions = new[] { new ResourceRef(seed.Root.Id.Value, Guid.NewGuid()) } }));

        var baselineId = await baselines.LockAsync(scopeFor,
            draft with { ApprovedRevisions = new[] { new ResourceRef(seed.Root.Id.Value, seed.Root.CurrentRevisionId!.Value) } });
        Assert.NotEqual(Guid.Empty, baselineId);

        var manifest = await ready.ServiceProvider
            .GetRequiredService<IPlanBaselineManifestRepository>()
            .GetByIdAsync(seed.Tenant.Id, seed.Project.Id, new BaselineId(baselineId));
        Assert.NotNull(manifest);
        Assert.Equal(BaselineHistoricalPrecision.Exact, manifest.HistoricalPrecision);
        Assert.True(manifest.HasValidChecksum());
        var pinned = Assert.Single(manifest.ApprovedRevisions);
        Assert.Equal(seed.Root.Id.Value, pinned.ItemId);
        Assert.Equal(seed.Root.CurrentRevisionId!.Value, pinned.RevisionId);

        var events = await ready.ServiceProvider
            .GetRequiredService<IProjectEventRepository>()
            .ListAsync(seed.Tenant.Id, seed.Project.Id);
        var locked = Assert.Single(events, projectEvent =>
            projectEvent.EventType == "plan.baseline.locked" &&
            projectEvent.BaselineId == new BaselineId(baselineId));
        Assert.True(locked.Sequence > 0);
        using var metadata = JsonDocument.Parse(locked.MetadataJson);
        Assert.Equal(
            manifest.ManifestChecksum,
            metadata.RootElement.GetProperty("manifestChecksum").GetString());

        var described = await baselines.DescribeAsync(scopeFor, baselineId);
        Assert.Equal("2.0", described.FormatVersion);
        Assert.Equal(seed.Root.Id.Value, Assert.Single(described.Revisions).Id);
        Assert.Contains(manifest.ManifestChecksum, described.ArtifactChecksums);
    }

    [Fact]
    public async Task Only_a_project_owner_or_admin_can_lock_a_baseline_or_suspend_drifted_campaigns()
    {
        var seed = await SeedAsync();
        using (var approval = _factory.Services.CreateScope())
        {
            await approval.ServiceProvider.GetRequiredService<PlanDesignService>()
                .AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            var db = approval.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            (await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id)).Approve(seed.Root.CurrentRevisionId!);
            await db.SaveChangesAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var baselines = scope.ServiceProvider.GetRequiredService<IPlanBaselines>();
        var editorScope = new AuthorizedScope(seed.Tenant.Id, seed.Editor.Id, seed.Project.Id, "test", "corr");
        var draft = new BaselineDraft("Goal", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "criterion" }, 1);

        // A Member (not Owner/Admin) cannot lock the plan or suspend campaigns on a prior baseline.
        await Assert.ThrowsAsync<NotFoundException>(() => baselines.LockAsync(editorScope, draft));
        await Assert.ThrowsAsync<NotFoundException>(() => baselines.SuspendDriftedCampaignsAsync(editorScope));

        var ownerScope = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        var baselineId = await baselines.LockAsync(ownerScope, draft);
        Assert.NotEqual(Guid.Empty, baselineId);
    }

    [Fact]
    public async Task Linking_a_newer_revision_repins_the_work_item_and_clears_the_stale_link_and_unlink_removes_it()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        var item = await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id);
        item.Approve(item.CurrentRevisionId!);
        await db.SaveChangesAsync();

        var firstLink = await design.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
            seed.Work.Id, seed.Root.Id, item.CurrentRevisionId!);

        // A new revision makes the link stale (reported via BuildDriftAsync, exercised through CoordinationService
        // in PlanDesignIntegrationTests' baseline test); here we verify re-pinning clears the old link outright.
        var nextRevision = item.AddRevision("1.0", "{\"summary\":\"Plan v2\"}", seed.Owner.Id, "revised", null, null, item.CurrentRevisionNumber);
        db.Add(nextRevision);
        await db.SaveChangesAsync();
        item.Approve(nextRevision.Id);
        await db.SaveChangesAsync();

        var repinned = await design.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id,
            seed.Work.Id, seed.Root.Id, nextRevision.Id);
        Assert.NotEqual(firstLink.Id, repinned.Id);

        var linksAfterRepin = await scope.ServiceProvider.GetRequiredService<IPlanDesignRepository>()
            .ListLinksAsync(seed.Tenant.Id, seed.Project.Id, default);
        var onlyLink = Assert.Single(linksAfterRepin, l => l.WorkItemId == seed.Work.Id && l.KnowledgeItemId == seed.Root.Id);
        Assert.Equal(nextRevision.Id, onlyLink.RevisionId);

        var removed = await design.UnlinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Work.Id, seed.Root.Id);
        Assert.Equal(1, removed);
        var linksAfterUnlink = await scope.ServiceProvider.GetRequiredService<IPlanDesignRepository>()
            .ListLinksAsync(seed.Tenant.Id, seed.Project.Id, default);
        Assert.DoesNotContain(linksAfterUnlink, l => l.WorkItemId == seed.Work.Id);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            design.UnlinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Work.Id, seed.Root.Id));
    }

    [Fact]
    public async Task Drift_report_distinguishes_added_changed_and_removed_items_without_cross_contamination()
    {
        var seed = await SeedAsync();
        using var scope = _factory.Services.CreateScope();
        var design = scope.ServiceProvider.GetRequiredService<PlanDesignService>();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var baselines = scope.ServiceProvider.GetRequiredService<IPlanBaselines>();
        var ownerScope = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");

        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id, seed.Root.Id, 0);
        var root = await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id);
        var child = await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Child.Id);
        root.Approve(root.CurrentRevisionId!);
        child.Approve(child.CurrentRevisionId!);
        await db.SaveChangesAsync();

        var baselineId = await baselines.LockAsync(ownerScope,
            new BaselineDraft("Baseline 1", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "criterion" }, 1));

        // Removed: child is taken out of the outline entirely after being baselined.
        await design.DetachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id);

        // Changed: root gets a new, approved revision.
        var nextRoot = root.AddRevision("1.0", "{\"summary\":\"v2\"}", seed.Owner.Id, "revised", null, null, root.CurrentRevisionNumber);
        db.Add(nextRoot);
        await db.SaveChangesAsync();
        root.Approve(nextRoot.Id);
        await db.SaveChangesAsync();

        // Added: a brand-new item, approved and attached to the outline for the first time.
        var extra = KnowledgeItem.Create(seed.Tenant.Id, seed.Project.Id, $"extra-{Guid.NewGuid():N}", "extra",
            Classification.Internal, RepresentationKind.Text, "doc.note", "1.0", seed.Owner.Id);
        var extraRevision = extra.AddRevision("1.0", "{\"summary\":\"new\"}", seed.Owner.Id, "new idea", null, null, 0);
        db.Add(extra);
        db.Add(extraRevision);
        await db.SaveChangesAsync();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, extra.Id, root.Id, 0);
        extra.Approve(extraRevision.Id);
        await db.SaveChangesAsync();

        var preview = await baselines.PreviewLockAsync(ownerScope);

        Assert.True(preview.Drift.HasDrift);
        Assert.Equal(baselineId, preview.Drift.LastBaselineId);
        Assert.Equal(1, preview.Drift.LastPlanVersion);
        Assert.Equal(new[] { extra.Key }, preview.Drift.AddedKeys);
        Assert.Equal(new[] { root.Key }, preview.Drift.ChangedKeys);
        Assert.Equal(new[] { child.Key }, preview.Drift.RemovedKeys);

        // Each item appears in exactly one list; the original bug conflated added/changed and cleared removed.
        Assert.DoesNotContain(root.Key, preview.Drift.AddedKeys);
        Assert.DoesNotContain(extra.Key, preview.Drift.ChangedKeys);
        Assert.DoesNotContain(child.Key, preview.Drift.ChangedKeys);
    }

    [Fact]
    public async Task Work_package_scope_comes_from_its_plan_version_and_nothing_progresses_after_a_newer_version_locks()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        Guid runtimeId;

        // Plan version 1: the approved root.
        using (var setup = _factory.Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<PlanDesignService>()
                .AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            var db = setup.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            (await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id)).Approve(seed.Root.CurrentRevisionId!);
            await db.SaveChangesAsync();
        }

        Guid campaignId, packageId, leaseId, targetId, queueItemId;
        long fence;
        using (var scope = _factory.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var registry = services.GetRequiredService<ICodebaseRegistry>();
            targetId = await registry.RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            var baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "criterion" }, 1));
            campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [targetId], "Build version 1", "Mediated", "camp-v1"));
            var scheduler = services.GetRequiredService<IParticipationScheduler>();

            // Scope must be content of this plan version, real work items and known specification topics.
            await Assert.ThrowsAsync<ConflictException>(() => scheduler.CreatePackageAsync(owner,
                new PackageDraft(campaignId, baselineId, "Outside the plan", [], [], [], [Guid.NewGuid()])));
            await Assert.ThrowsAsync<NotFoundException>(() => scheduler.CreatePackageAsync(owner,
                new PackageDraft(campaignId, baselineId, "Unknown topic", [], [], [], SpecTopics: ["no.such.topic"])));

            packageId = await scheduler.CreatePackageAsync(owner, new PackageDraft(
                campaignId, baselineId, "Implement the idea", [], [], [],
                [seed.Root.CurrentRevisionId!.Value], [seed.Work.Id.Value], ["backend.language"]));
            var package = await services.GetRequiredService<ICoordinationRepository>()
                .GetWorkPackageByIdAsync(seed.Tenant.Id, new WorkPackageId(packageId));
            Assert.Equal([seed.Root.CurrentRevisionId!.Value], package!.ScopeRevisionIds);
            Assert.False(package.IsUnscoped);

            // A lease is only given to a registered, connected runtime of this project.
            runtimeId = await services.GetRequiredService<IRuntimeRegistry>().RegisterAsync(owner,
                new RuntimeRegistration(seed.Owner.Id.Value, "laptop", "1.0", ["code.write"], $"attest-{Guid.NewGuid():N}"));
            var leases = services.GetRequiredService<ILeaseAuthority>();
            var lease = await leases.AcquireAsync(owner, new LeaseRequest(
                packageId, runtimeId, "src/app", DateTimeOffset.UtcNow.AddMinutes(10), 0, "lease-1"));
            leaseId = lease.Id;
            fence = lease.Fence;

            var changeSetId = await registry.RecordChangeSetAsync(owner,
                new ChangeSetDraft(packageId, targetId, "github:pr/1", "def5678", ["src/app/Program.cs"]));
            queueItemId = await services.GetRequiredService<IIntegrationQueue>()
                .EnqueueAsync(owner, changeSetId, $"queue-{Guid.NewGuid():N}");
        }

        // The Owner changes the plan and locks version 2, which suspends the version-1 campaign.
        using (var change = _factory.Services.CreateScope())
        {
            var db = change.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            var root = await db.KnowledgeItems.SingleAsync(i => i.Id == seed.Root.Id);
            var next = root.AddRevision("1.0", "{\"summary\":\"Changed idea\"}", seed.Owner.Id, "changed", null, null, root.CurrentRevisionNumber);
            db.Add(next);
            await db.SaveChangesAsync();
            root.Approve(next.Id);
            await db.SaveChangesAsync();
            await change.ServiceProvider.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 2", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), new[] { "criterion" }, 2));
        }

        // Nothing on the old version can progress any more, and work already queued is refused, not merged.
        using (var after = _factory.Services.CreateScope())
        {
            var services = after.ServiceProvider;
            var leases = services.GetRequiredService<ILeaseAuthority>();
            await Assert.ThrowsAsync<ConflictException>(() => leases.AcquireAsync(owner, new LeaseRequest(
                packageId, runtimeId, "src/other", DateTimeOffset.UtcNow.AddMinutes(10), 0, "lease-2")));
            await Assert.ThrowsAsync<ConflictException>(() =>
                leases.RenewAsync(owner, leaseId, fence, DateTimeOffset.UtcNow.AddMinutes(20), runtimeId));
            await Assert.ThrowsAsync<ConflictException>(() => services.GetRequiredService<ICodebaseRegistry>()
                .RecordChangeSetAsync(owner, new ChangeSetDraft(packageId, targetId, "github:pr/2", "aaa1111", ["src/app/x.cs"])));

            var decision = await services.GetRequiredService<IIntegrationQueue>().DecideAsync(owner, queueItemId, fence);
            Assert.Equal("Rejected", decision.Outcome);
            Assert.Contains("suspended", decision.Reason);

            // Releasing a lease is always allowed, so agents can let go cleanly.
            await leases.ReleaseAsync(owner, leaseId, fence, runtimeId);
        }

        // The REST surface Studio reads from reports the same status.
        using var client = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var base_ = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination";

        using var planStatus = await client.GetAsync($"{base_}/plan-status");
        Assert.Equal(HttpStatusCode.OK, planStatus.StatusCode);
        using var planDoc = await planStatus.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(2, planDoc!.RootElement.GetProperty("currentPlanVersion").GetInt32());
        var campaignStatus = Assert.Single(planDoc.RootElement.GetProperty("campaigns").EnumerateArray());
        Assert.False(campaignStatus.GetProperty("onCurrentPlan").GetBoolean());
        Assert.Equal("Suspended", campaignStatus.GetProperty("status").GetString());

        using var workStatus = await client.GetAsync($"{base_}/packages/{packageId}/status");
        Assert.Equal(HttpStatusCode.OK, workStatus.StatusCode);
        using var workDoc = await workStatus.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.False(workDoc!.RootElement.GetProperty("canProgress").GetBoolean());
        Assert.Contains("suspended", workDoc.RootElement.GetProperty("blockedReason").GetString());
        Assert.False(workDoc.RootElement.GetProperty("unscoped").GetBoolean());

        using var missing = await client.GetAsync($"{base_}/packages/{Guid.NewGuid()}/status");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var listed = await client.GetAsync($"{base_}/campaigns/{campaignId}/packages");
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        using var listedDoc = await listed.Content.ReadFromJsonAsync<JsonDocument>();
        var listedPackage = Assert.Single(listedDoc!.RootElement.EnumerateArray());
        Assert.False(listedPackage.GetProperty("canProgress").GetBoolean());
    }

    [Fact]
    public async Task Locking_the_same_revisions_leaves_the_running_campaign_in_place()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        Guid campaignId;
        Guid packageId;

        using (var setup = _factory.Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<PlanDesignService>()
                .AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            var db = setup.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
            (await db.KnowledgeItems.SingleAsync(item => item.Id == seed.Root.Id)).Approve(seed.Root.CurrentRevisionId!);
            await db.SaveChangesAsync();
            var registry = setup.ServiceProvider.GetRequiredService<ICodebaseRegistry>();
            var targetId = await registry.RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            var baselineId = await setup.ServiceProvider.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), ["criterion"], 1));
            campaignId = await setup.ServiceProvider.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [targetId], "Build version 1", "Mediated", $"camp-{Guid.NewGuid():N}"));
            packageId = await setup.ServiceProvider.GetRequiredService<IParticipationScheduler>().CreatePackageAsync(owner,
                new PackageDraft(campaignId, baselineId, "Implement the idea", [], [], [],
                    [seed.Root.CurrentRevisionId!.Value]));
            await setup.ServiceProvider.GetRequiredService<ICampaignCoordinator>().TransitionAsync(owner,
                campaignId, new TransitionCommand("Active", "start", 1, $"start-{Guid.NewGuid():N}"));
            await setup.ServiceProvider.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 2", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), ["criterion"], 2));
        }

        using var client = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var base_ = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination";
        using var planStatus = await client.GetAsync($"{base_}/plan-status");
        Assert.Equal(HttpStatusCode.OK, planStatus.StatusCode);
        using var planDoc = await planStatus.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(2, planDoc!.RootElement.GetProperty("currentPlanVersion").GetInt32());
        Assert.Empty(planDoc.RootElement.GetProperty("approvedRevisionDrift").EnumerateArray());
        var campaign = Assert.Single(planDoc.RootElement.GetProperty("campaigns").EnumerateArray());
        Assert.Equal(campaignId, campaign.GetProperty("id").GetGuid());
        Assert.True(campaign.GetProperty("onCurrentPlan").GetBoolean());
        Assert.Equal("Active", campaign.GetProperty("status").GetString());

        using var workStatus = await client.GetAsync($"{base_}/packages/{packageId}/status");
        using var workDoc = await workStatus.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.True(workDoc!.RootElement.GetProperty("canProgress").GetBoolean());
        Assert.True(workDoc.RootElement.GetProperty("onCurrentPlan").GetBoolean());

        using var after = _factory.Services.CreateScope();
        var suspended = await after.ServiceProvider.GetRequiredService<IPlanBaselines>()
            .SuspendDriftedCampaignsAsync(owner);
        Assert.Equal(0, suspended);
    }

    [Fact]
    public async Task Plan_status_names_an_approved_revision_that_execution_does_not_follow_yet()
    {
        var seed = await SeedAsync();
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        Guid packageId;
        Guid nextRevisionId;

        using (var setup = _factory.Services.CreateScope())
        {
            var services = setup.ServiceProvider;
            await services.GetRequiredService<PlanDesignService>()
                .AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
            var db = services.GetRequiredService<DevWeaveDbContext>();
            var root = await db.KnowledgeItems.SingleAsync(item => item.Id == seed.Root.Id);
            root.Approve(seed.Root.CurrentRevisionId!);
            await db.SaveChangesAsync();
            var targetId = await services.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
            var baselineId = await services.GetRequiredService<IPlanBaselines>().LockAsync(owner,
                new BaselineDraft("Version 1", Array.Empty<ResourceRef>(), Array.Empty<Guid>(), ["criterion"], 1));
            var campaignId = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
                new CampaignDraft(baselineId, [targetId], "Build version 1", "Mediated", $"camp-{Guid.NewGuid():N}"));
            packageId = await services.GetRequiredService<IParticipationScheduler>().CreatePackageAsync(owner,
                new PackageDraft(campaignId, baselineId, "Implement the idea", [], [], [],
                    [seed.Root.CurrentRevisionId!.Value]));
            var next = root.AddRevision("1.0", "{\"summary\":\"Waiting\"}", seed.Owner.Id, "revised", null, null, root.CurrentRevisionNumber);
            db.Add(next);
            await db.SaveChangesAsync();
            root.Approve(next.Id);
            await db.SaveChangesAsync();
            nextRevisionId = next.Id.Value;
        }

        using var client = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var base_ = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination";
        using var planStatus = await client.GetAsync($"{base_}/plan-status");
        using var planDoc = await planStatus.Content.ReadFromJsonAsync<JsonDocument>();
        var drift = Assert.Single(planDoc!.RootElement.GetProperty("approvedRevisionDrift").EnumerateArray());
        Assert.Equal(seed.Root.Key, drift.GetProperty("key").GetString());
        Assert.Equal(seed.Root.CurrentRevisionId!.Value, drift.GetProperty("lockedRevisionId").GetGuid());
        Assert.Equal(nextRevisionId, drift.GetProperty("approvedRevisionId").GetGuid());
        Assert.Contains("person", drift.GetProperty("instruction").GetString(), StringComparison.OrdinalIgnoreCase);

        using var workStatus = await client.GetAsync($"{base_}/packages/{packageId}/status");
        using var workDoc = await workStatus.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.True(workDoc!.RootElement.GetProperty("canProgress").GetBoolean());
        var packageDrift = Assert.Single(workDoc.RootElement.GetProperty("revisionDrift").EnumerateArray());
        Assert.Equal(seed.Root.Key, packageDrift.GetProperty("key").GetString());
        Assert.Equal(nextRevisionId, packageDrift.GetProperty("approvedRevisionId").GetGuid());
    }

    [Theory]
    [InlineData("Minor", "1.1")]
    [InlineData("Major", "2.0")]
    [InlineData(null, "2.0")]
    public async Task Rule04_A_new_version_leaves_work_it_does_not_reach_where_it_is(string? kind, string version)
    {
        var seed = await SeedAsync();
        var running = await BuildVersionOneAsync(seed);
        await ReviseAsync(seed, seed.Root, "Changed idea");
        using var client = _factory.CreateAuthenticatedHumanClient(seed.Tenant.Id.Value, seed.Owner.Id.Value);
        var coordination = $"/tenants/{seed.Tenant.Id.Value}/projects/{seed.Project.Id.Value}/coordination";

        // What the owner reads before the lock is what happens.
        var preview = await client.GetFromJsonAsync<JsonElement>($"{coordination}/baselines/preview");
        Assert.Equal("1.0", preview.GetProperty("currentVersion").GetString());
        var advice = preview.GetProperty("advice");
        Assert.Equal("Minor", advice.GetProperty("suggested").GetString());
        var choice = advice.GetProperty("choices").EnumerateArray().Single(option => option.GetProperty("kind").GetString() == (kind ?? "Major"));
        Assert.Equal(version, choice.GetProperty("version").GetString());
        string Effect(Guid package) => choice.GetProperty("effects").EnumerateArray().Single(effect => effect.GetProperty("workPackageId").GetGuid() == package).GetProperty("effect").GetString()!;
        Assert.Equal("GoesOn", Effect(running.Free));
        Assert.Equal(kind == "Minor" ? "ReadsAgain" : "Stops", Effect(running.Changed));
        Assert.Equal(kind == "Minor" ? "GoesOnAndChecks" : "Stops", Effect(running.Unnamed));

        using (var locked = await client.PostAsJsonAsync($"{coordination}/baselines", new { goal = "Next", approvedRevisions = Array.Empty<object>(), dependencies = Array.Empty<Guid>(), acceptanceCriteria = new[] { "It works" }, expectedPlanVersion = 2, kind }))
            Assert.True(locked.IsSuccessStatusCode, await locked.Content.ReadAsStringAsync());

        var status = await client.GetFromJsonAsync<JsonElement>($"{coordination}/plan-status");
        Assert.Equal(version, status.GetProperty("currentVersion").GetString());
        var first = status.GetProperty("campaigns").EnumerateArray().Single(campaign => campaign.GetProperty("id").GetGuid() == running.Campaign);
        Assert.Equal(("Active", true, "1.0"), (first.GetProperty("status").GetString(), first.GetProperty("onCurrentPlan").GetBoolean(), first.GetProperty("version").GetString()));

        // Same package, same lease, no word to the agent.
        async Task<JsonElement> WorkAsync(Guid package) => await client.GetFromJsonAsync<JsonElement>($"{coordination}/packages/{package}/status");
        var free = await WorkAsync(running.Free);
        Assert.True(free.GetProperty("canProgress").GetBoolean());
        Assert.True(free.GetProperty("onCurrentPlan").GetBoolean());
        Assert.Equal(JsonValueKind.Null, free.GetProperty("planNote").ValueKind);
        Assert.Equal(JsonValueKind.Null, free.GetProperty("continuationWorkPackageId").ValueKind);
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        await WithAsync<ILeaseAuthority, LeaseView>(leases => leases.RenewAsync(owner, running.FreeLease.Id, running.FreeLease.Fence, DateTimeOffset.UtcNow.AddMinutes(20), running.Runtime));

        var unnamed = await WorkAsync(running.Unnamed);
        Assert.Equal(kind == "Minor", unnamed.GetProperty("canProgress").GetBoolean());
        if (kind == "Minor")
            Assert.Contains("does not say what it builds", unnamed.GetProperty("planNote").GetString());
        else
            Assert.Contains("plan version 2.0 stopped it", unnamed.GetProperty("blockedReason").GetString());

        // New work starts on the current version, also in a campaign that goes on.
        await WithAsync<IParticipationScheduler, bool>(async scheduler =>
        {
            var refused = await Assert.ThrowsAsync<ConflictException>(() => scheduler.CreatePackageAsync(owner, new PackageDraft(running.Campaign, running.Version, "Something new", [], [], [], [seed.Child.CurrentRevisionId!.Value])));
            Assert.Contains($"version 1.0 was replaced by version {version}", refused.Message);
            return true;
        });

        // Stopped by hand, the campaign can start again for the work that goes on.
        foreach (var state in new[] { "Suspended", "Active" })
            using (var moved = await client.PostAsJsonAsync($"{coordination}/campaigns/{running.Campaign}/transition", new { targetState = state, expectedVersion = 1, reason = "A short break.", idempotencyKey = Guid.NewGuid().ToString() }))
                Assert.True(moved.IsSuccessStatusCode, await moved.Content.ReadAsStringAsync());

        // Finished work is checked again when its requirement changed.
        using var scope = _factory.Services.CreateScope();
        var work = await scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>().WorkItems.SingleAsync(item => item.Id == seed.Work.Id);
        Assert.Equal((ReportedExecutionState.Completed, WorkVerificationState.Unverified, WorkApprovalState.Pending), (work.ReportedState, work.VerificationState, work.ApprovalState));
    }

    [Fact]
    public async Task Rule04_After_a_minor_version_an_agent_reads_a_changed_requirement_and_goes_on()
    {
        var seed = await SeedAsync();
        var running = await BuildVersionOneAsync(seed);
        var planned = WorkItem.Create(seed.Tenant.Id, seed.Project.Id, "planned", "Deliver more", "Build it", null, null, null, WorkPriority.Normal, seed.Owner.Id);
        await WithAsync<DevWeaveDbContext, int>(async db =>
        {
            db.Add(planned);
            db.Add(PlanWorkLink.Create(seed.Tenant.Id, seed.Project.Id, planned.Id, seed.Root.Id, seed.Root.CurrentRevisionId!, seed.Owner.Id));
            return await db.SaveChangesAsync();
        });
        var next = await ReviseAsync(seed, seed.Root, "Changed idea");
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        await LockAsync(owner, 2, "Minor");

        Task<WorkPackageStatusView> WorkAsync(Guid package) => WithAsync<IWorkStatusReader, WorkPackageStatusView>(status => status.GetWorkStatusAsync(owner, package));
        Task<WorkPackageStatusView> ConfirmAsync(Guid package, string note) => WithAsync<IWorkStatusReader, WorkPackageStatusView>(status => status.ConfirmDesignReadAsync(owner, package, note));
        var before = await WorkAsync(running.Changed);
        Assert.False(before.CanProgress);
        Assert.Contains("confirm_design_read", before.BlockedReason);
        var goesOnAs = before.ContinuationWorkPackageId!.Value;

        // It builds the new text, with the same files in hand, and waits until somebody has read it.
        var changed = await WorkAsync(goesOnAs);
        Assert.False(changed.CanProgress);
        Assert.Equal("1.1", changed.Version);
        Assert.Equal([next], changed.ImplementsRevisionIds);
        TaskLease lease = null!;
        await WithAsync<DevWeaveDbContext, bool>(async db =>
        {
            lease = await db.TaskLeases.SingleAsync(row => row.WorkPackageId == new WorkPackageId(goesOnAs));
            return true;
        });
        Assert.Equal((LeaseStatus.Active, running.ChangedLease.ResourceScope, running.ChangedLease.Branch), (lease.Status, lease.ResourceScope, lease.Branch));
        var renew = () => WithAsync<ILeaseAuthority, LeaseView>(leases => leases.RenewAsync(owner, lease.Id.Value, lease.Fence, DateTimeOffset.UtcNow.AddMinutes(20), running.Runtime));
        await Assert.ThrowsAsync<ConflictException>(renew);

        await Assert.ThrowsAsync<ArgumentException>(() => ConfirmAsync(goesOnAs, " "));
        await Assert.ThrowsAsync<ConflictException>(() => ConfirmAsync(running.Free, "Nothing to read."));
        await Assert.ThrowsAsync<NotFoundException>(() => WithAsync<IWorkStatusReader, WorkPackageStatusView>(status =>
            status.ConfirmDesignReadAsync(owner with { ProjectId = seed.OtherProjectItem.ProjectId }, goesOnAs, "Not mine.")));
        Assert.True((await ConfirmAsync(goesOnAs, "The summary changed. The screen stays, its title changes.")).CanProgress);
        await renew();

        // Planned work follows the new text by itself. A later version that does not reach the work asks nothing again.
        var links = await WithAsync<IPlanDesignRepository, IReadOnlyList<PlanWorkLink>>(plans => plans.ListLinksAsync(seed.Tenant.Id, seed.Project.Id, CancellationToken.None));
        Assert.Equal(next, links.Single(link => link.WorkItemId == planned.Id).RevisionId.Value);
        Assert.Equal(seed.Root.CurrentRevisionId, links.Single(link => link.WorkItemId == seed.Work.Id).RevisionId);
        await ReviseAsync(seed, seed.Child, "Changed module");
        await LockAsync(owner, 3, "Minor");
        Assert.True((await WorkAsync(goesOnAs)).CanProgress);
        Assert.False((await WorkAsync(running.Free)).CanProgress);
    }

    [Fact]
    public async Task Work_a_major_version_stopped_waits_for_its_decision_through_later_versions()
    {
        var seed = await SeedAsync();
        var running = await BuildVersionOneAsync(seed);
        await WithAsync<DevWeaveDbContext, int>(db =>
        {
            db.Add(Relationship.Create(seed.Tenant.Id, seed.Project.Id, seed.Child.Id, seed.Root.Id, RelationTypeCodes.DependsOn, seed.Owner.Id));
            return db.SaveChangesAsync();
        });
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        await ReviseAsync(seed, seed.Root, "Changed idea");
        await LockAsync(owner, 2, "Major");
        Task<WorkPackageStatusView> FreeAsync() => WithAsync<IWorkStatusReader, WorkPackageStatusView>(status => status.GetWorkStatusAsync(owner, running.Free));
        Assert.False((await FreeAsync()).CanProgress);

        await ReviseAsync(seed, seed.Root, "Changed once more");
        await LockAsync(owner, 3, "Minor");
        Assert.False((await FreeAsync()).CanProgress);
        Assert.Equal("2.1", (await WithAsync<IWorkStatusReader, PlanStatusView>(status => status.GetPlanStatusAsync(owner))).CurrentVersion);
        await Assert.ThrowsAsync<ArgumentException>(() => LockAsync(owner, 4, "Tiny"));
    }

    private sealed record Running(Guid Version, Guid Campaign, Guid Changed, Guid Free, Guid Unnamed, Guid Runtime, LeaseView ChangedLease, LeaseView FreeLease);

    /// <summary>Version 1.0 with three pieces of work that are going on: on the idea, on the module, and one that names nothing.</summary>
    private async Task<Running> BuildVersionOneAsync(Seed seed)
    {
        var owner = new AuthorizedScope(seed.Tenant.Id, seed.Owner.Id, seed.Project.Id, "test", "corr");
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var design = services.GetRequiredService<PlanDesignService>();
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Root.Id, null, 0);
        await design.AttachAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Child.Id, seed.Root.Id, 0);
        var db = services.GetRequiredService<DevWeaveDbContext>();
        (await db.KnowledgeItems.SingleAsync(item => item.Id == seed.Root.Id)).Approve(seed.Root.CurrentRevisionId!);
        (await db.KnowledgeItems.SingleAsync(item => item.Id == seed.Child.Id)).Approve(seed.Child.CurrentRevisionId!);
        var work = await db.WorkItems.SingleAsync(item => item.Id == seed.Work.Id);
        work.Report(ReportedExecutionState.Completed, seed.Editor.Id, "done", work.Version);
        work.Verify(seed.Reviewer.Id, "checked", work.Version);
        work.Approve(seed.Owner.Id, "accepted", work.Version);
        await db.SaveChangesAsync();
        await design.LinkAsync(seed.Tenant.Id, seed.Project.Id, seed.Owner.Id, seed.Work.Id, seed.Root.Id, seed.Root.CurrentRevisionId!);

        var target = await services.GetRequiredService<ICodebaseRegistry>().RegisterAsync(owner, "github", "acme/app", "main", "abc1234");
        var version = await LockAsync(owner, 1, null);
        var campaign = await services.GetRequiredService<ICampaignCoordinator>().CreateAsync(owner,
            new CampaignDraft(version, [target], "Build version 1", "Mediated", $"camp-{Guid.NewGuid():N}"));
        var scheduler = services.GetRequiredService<IParticipationScheduler>();
        Task<Guid> PackageAsync(string objective, params Guid[] revisions) => scheduler.CreatePackageAsync(owner, new PackageDraft(campaign, version, objective, [], [], [], revisions));
        var changed = await PackageAsync("Implement the changed idea", seed.Root.CurrentRevisionId!.Value);
        var free = await PackageAsync("Implement the untouched module", seed.Child.CurrentRevisionId!.Value);
        var unnamed = await PackageAsync("Tidy up");
        await services.GetRequiredService<ICampaignCoordinator>().TransitionAsync(owner, campaign, new TransitionCommand("Active", "Go.", 1, Guid.NewGuid().ToString()));
        var runtime = await services.GetRequiredService<IRuntimeRegistry>().RegisterAsync(owner,
            new RuntimeRegistration(seed.Owner.Id.Value, "laptop", "1.0", ["code.write"], $"attest-{Guid.NewGuid():N}"));
        var leases = services.GetRequiredService<ILeaseAuthority>();
        Task<LeaseView> TakeAsync(Guid package, string part) => leases.AcquireAsync(owner, new LeaseRequest(package, runtime, part, DateTimeOffset.UtcNow.AddMinutes(10), 0, $"lease-{Guid.NewGuid():N}"));
        return new Running(version, campaign, changed, free, unnamed, runtime, await TakeAsync(changed, "src/idea"), await TakeAsync(free, "src/module"));
    }

    private async Task<Guid> ReviseAsync(Seed seed, KnowledgeItem item, string summary)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var row = await db.KnowledgeItems.SingleAsync(entry => entry.Id == item.Id);
        var next = row.AddRevision("1.0", $"{{\"summary\":\"{summary}\"}}", seed.Owner.Id, "changed", null, null, row.CurrentRevisionNumber);
        db.Add(next);
        await db.SaveChangesAsync();
        row.Approve(next.Id);
        await db.SaveChangesAsync();
        return next.Id.Value;
    }

    private Task<Guid> LockAsync(AuthorizedScope owner, int count, string? kind) =>
        WithAsync<IPlanBaselines, Guid>(plans => plans.LockAsync(owner, new BaselineDraft($"Lock {count}", [], [], ["It works"], count, kind)));

    private async Task<TResult> WithAsync<TService, TResult>(Func<TService, Task<TResult>> use) where TService : notnull
    {
        using var scope = _factory.Services.CreateScope();
        return await use(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task<Seed> SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        var tenant = Tenant.Create($"Plan {Guid.NewGuid():N}");
        var owner = Principal.Create(tenant.Id, $"owner-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var editor = Principal.Create(tenant.Id, $"editor-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var reviewer = Principal.Create(tenant.Id, $"reviewer-{Guid.NewGuid():N}@example.test", PrincipalType.Human);
        var profile = LifecycleProfile.Create(tenant.Id, Guid.NewGuid().ToString("N"), "Plan", "1");
        var project = Project.Create(tenant.Id, "App", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        var other = Project.Create(tenant.Id, "Other", Guid.NewGuid().ToString("N"), null, profile.Id, owner.Id);
        db.AddRange(tenant, owner, editor, reviewer, profile, project, other);
        db.AddRange(ProjectMembership.Grant(tenant.Id, project.Id, owner.Id, ProjectRole.Owner),
            ProjectMembership.Grant(tenant.Id, project.Id, editor.Id, ProjectRole.Member),
            ProjectMembership.Grant(tenant.Id, project.Id, reviewer.Id, ProjectRole.Admin));
        var root = NewItem(tenant.Id, project.Id, owner.Id, "idea");
        var child = NewItem(tenant.Id, project.Id, owner.Id, "module");
        var outside = NewItem(tenant.Id, other.Id, owner.Id, "outside");
        var revisions = new[] { NewRevision(root, owner.Id), NewRevision(child, owner.Id), NewRevision(outside, owner.Id) };
        var work = WorkItem.Create(tenant.Id, project.Id, "work", "Deliver module", "Build it", null, null, null,
            WorkPriority.Normal, owner.Id);
        db.AddRange(root, child, outside, work);
        db.AddRange(revisions);
        if (!await db.SchemaDefinitions.AnyAsync(schema => schema.Namespace == "doc.note" && schema.Version == "1.0"))
        {
            var note = SchemaDefinition.Create("doc.note", "1.0", "platform", "Note", "{\"type\":\"object\"}");
            note.Publish();
            db.Add(note);
        }
        await db.SaveChangesAsync();
        return new(tenant, project, owner, editor, reviewer, root, child, outside, work);
    }

    private static KnowledgeItem NewItem(TenantId tenant, ProjectId project, PrincipalId actor, string key) =>
        KnowledgeItem.Create(tenant, project, $"{key}-{Guid.NewGuid():N}", key, Classification.Internal,
            RepresentationKind.Text, "doc.note", "1.0", actor);

    private static KnowledgeRevision NewRevision(KnowledgeItem item, PrincipalId actor) =>
        item.AddRevision("1.0", "{\"summary\":\"Plan\"}", actor, "Initial idea", null, null, 0);

    private sealed record Seed(Tenant Tenant, Project Project, Principal Owner, Principal Editor,
        Principal Reviewer, KnowledgeItem Root, KnowledgeItem Child, KnowledgeItem OtherProjectItem, WorkItem Work);
}
