using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Contracts.Identity.V1;
using DevWeave.Contracts.Projects.V1;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Coordination;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DevWeave.Api.IntegrationTests;

public sealed class ParticipationAndQueueIntegrationTests : IClassFixture<IdentityTestFactory>
{
    private readonly IdentityTestFactory _factory;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ParticipationAndQueueIntegrationTests(IdentityTestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MCP_001_participation_and_queue_lifecycle_works()
    {
        // 1. Setup Tenant and Agent
        var (client, tenant, user) = await _factory.CreateAuthenticatedHumanClientAsync();
        var project = await _factory.CreateProjectAsync(tenant.Id);
        var agent = await _factory.CreateAgentAsync(tenant.Id, project.Id);
        
        // 2. Register Runtime
        Guid runtimeId;
        using (var scope = _factory.Services.CreateScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<IRuntimeRegistry>();
            runtimeId = await registry.RegisterAsync(
                new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(agent.Id), new ProjectId(project.Id), "Register", "trace"),
                new RuntimeRegistration(agent.Id, "TestRuntime", "1.0", new List<string> { "code.write" }, "attest-1"));
        }

        // 3. Create Campaign against a real project baseline
        Guid campaignId;
        using (var scope = _factory.Services.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICoordinationRepository>();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var baseline = PlanBaseline.Lock(
                new TenantId(tenant.Id),
                new ProjectId(project.Id),
                "Participation test baseline",
                Array.Empty<Guid>(),
                Array.Empty<Guid>(),
                new[] { "ok" },
                1);
            await repo.AddBaselineAsync(baseline);
            await uow.SaveChangesAsync();

            var actor = new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(user.Id), new ProjectId(project.Id), "Create", "trace");
            var pinned = await scope.ServiceProvider.GetRequiredService<ICodebaseRegistry>()
                .RegisterAsync(actor, "github", "acme/bugs", "main", "abc1234");
            var coordinator = scope.ServiceProvider.GetRequiredService<ICampaignCoordinator>();
            campaignId = await coordinator.CreateAsync(
                actor,
                new CampaignDraft(baseline.Id.Value, new List<Guid> { pinned }, "Fix bugs", "Autonomous", "camp-1"));
        }

        // 4. Participation Offer
        Guid offerId;
        using (var scope = _factory.Services.CreateScope())
        {
            var scheduler = scope.ServiceProvider.GetRequiredService<IParticipationScheduler>();
            offerId = await scheduler.OfferAsync(
                new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(user.Id), new ProjectId(project.Id), "Offer", "trace"),
                new OfferDraft(campaignId, runtimeId, new List<string> { "code.write" }, DateTimeOffset.UtcNow.AddHours(1)));
        }

        // 5. Decide Offer
        using (var scope = _factory.Services.CreateScope())
        {
            var scheduler = scope.ServiceProvider.GetRequiredService<IParticipationScheduler>();
            var decision = await scheduler.DecideAsync(
                new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(agent.Id), new ProjectId(project.Id), "Decide", "trace"),
                offerId, true);
            
            Assert.Equal("Accepted", decision.Outcome);
        }

        // 6. Integration Queue: only a real change set on an open work package can be queued.
        Guid changeSetId;
        Guid queueItemId;
        using (var scope = _factory.Services.CreateScope())
        {
            var agentScope = new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(agent.Id), new ProjectId(project.Id), "Enqueue", "trace");
            var humanScope = new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(user.Id), new ProjectId(project.Id), "Package", "trace");
            var queue = scope.ServiceProvider.GetRequiredService<IIntegrationQueue>();
            var scheduler = scope.ServiceProvider.GetRequiredService<IParticipationScheduler>();
            var registry = scope.ServiceProvider.GetRequiredService<ICodebaseRegistry>();
            var repo = scope.ServiceProvider.GetRequiredService<ICoordinationRepository>();

            await Assert.ThrowsAsync<NotFoundException>(() =>
                queue.EnqueueAsync(agentScope, Guid.NewGuid(), "idempotency-queue-missing"));

            var campaign = (await repo.GetCampaignByIdAsync(new TenantId(tenant.Id), new CampaignId(campaignId)))!;
            var packageId = await scheduler.CreatePackageAsync(humanScope,
                new PackageDraft(campaignId, campaign.BaselineId, "Fix the checkout bug",
                    Array.Empty<Guid>(), Array.Empty<string>(), Array.Empty<string>()));
            var targetId = await registry.RegisterAsync(humanScope, "github", "acme/bugs", "main", "abc1234");
            await scope.ServiceProvider.GetRequiredService<ILeaseAuthority>().AcquireAsync(agentScope,
                new LeaseRequest(packageId, runtimeId, "src", DateTimeOffset.UtcNow.AddMinutes(10), 0, "lease-1"));
            changeSetId = await registry.RecordChangeSetAsync(agentScope,
                new ChangeSetDraft(packageId, targetId, "github:pr/7", "def5678", new[] { "src/Checkout.cs" }));
            queueItemId = await queue.EnqueueAsync(agentScope, changeSetId, "idempotency-queue-1");
        }

        // 7. Decide Integration
        using (var scope = _factory.Services.CreateScope())
        {
            var queue = scope.ServiceProvider.GetRequiredService<IIntegrationQueue>();
            var decision = await queue.DecideAsync(
                new AuthorizedScope(new TenantId(tenant.Id), new PrincipalId(user.Id), new ProjectId(project.Id), "Integrate", "trace"),
                queueItemId, 12345);
            
            Assert.Equal("Accepted", decision.Outcome);
        }
    }
}
