using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.ProjectGraph;
using DevWeave.Infrastructure.Git;
using DevWeave.Infrastructure.Integrations;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Infrastructure.Persistence.Outbox;
using DevWeave.Infrastructure.ProjectGraph;
using DevWeave.Infrastructure.Repositories;
using DevWeave.Infrastructure.Schema;
using DevWeave.Infrastructure.Security;
using DevWeave.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddDbContext<DevWeaveDbContext>((serviceProvider, options) =>
        {
            // Resolve the connection string lazily (at DbContext creation) rather than eagerly at
            // registration. Integration tests replace this value through WebApplicationFactory's
            // ConfigureAppConfiguration, which is only visible on the final IConfiguration after
            // the host is built; an eager read bakes in the appsettings value before that happens.
            var resolvedConfiguration = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = resolvedConfiguration.GetConnectionString("DevWeave");

            options.UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.MigrationsAssembly(typeof(DevWeaveDbContext).Assembly.FullName);
            });
            options.AddInterceptors(serviceProvider.GetRequiredService<TenantSessionConnectionInterceptor>());
        });

        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<TenantSessionConnectionInterceptor>();
        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<IPrincipalRepository, PrincipalRepository>();
        services.AddScoped<IMembershipRepository, MembershipRepository>();
        services.AddScoped<ISupportAccessGrantRepository, SupportAccessGrantRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectReferenceRepository, ProjectReferenceRepository>();
        services.AddScoped<IProjectMembershipRepository, ProjectMembershipRepository>();
        services.AddScoped<IProjectEventRepository, ProjectEventRepository>();
        services.AddScoped<IProjectGraphSource, EfProjectGraphSource>();
        services.AddScoped<ILifecycleProfileRepository, LifecycleProfileRepository>();
        services.AddScoped<IWorkPlanningRepository, WorkPlanningRepository>();
        services.AddScoped<ISourceControlRepository, SourceControlRepository>();
        services.AddScoped<ISourceControlPolicyRepository, SourceControlPolicyRepository>();
        services.AddScoped<IPlanDesignRepository, PlanDesignRepository>();
        services.AddScoped<IKnowledgeQuestionRepository, KnowledgeQuestionRepository>();
        services.AddScoped<IAssistantRepository, AssistantRepository>();
        services.AddScoped<IInitialPlanProposalRepository, InitialPlanProposalRepository>();
        services.AddScoped<IKnowledgeItemRepository, KnowledgeItemRepository>();
        services.AddScoped<IKnowledgeRevisionRepository, KnowledgeRevisionRepository>();
        services.AddScoped<IKnowledgeSearchRepository, KnowledgeSearchRepository>();
        services.AddScoped<ISchemaDefinitionRepository, SchemaDefinitionRepository>();
        services.AddScoped<IKnowledgeTypeDefinitionRepository, KnowledgeTypeDefinitionRepository>();
        services.AddScoped<IRelationTypeRepository, RelationTypeRepository>();
        services.AddScoped<IRelationshipRepository, RelationshipRepository>();
        services.AddScoped<IActivityRepository, ActivityRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();
        services.AddScoped<IProjectHistoryRepository, ProjectHistoryRepository>();
        services.AddScoped<IArtifactRepository, ArtifactRepository>();
        services.AddScoped<ICoordinationRepository, CoordinationRepository>();
        services.AddScoped<IWorkPackageImpactSource>(sp => sp.GetRequiredService<ICoordinationRepository>());
        services.AddScoped<IPlanBaselineManifestRepository, PlanBaselineManifestRepository>();
        services.AddScoped<ICommercialRepository, CommercialRepository>();
        services.AddScoped<IEvidenceRepository, EvidenceRepository>();
        services.AddScoped<IRequirementChangeSetRepository, RequirementChangeSetRepository>();
        services.AddScoped<IImpactAnalysisReportRepository, ImpactAnalysisReportRepository>();
        services.AddScoped<IPlanRebaseDecisionRepository, PlanRebaseDecisionRepository>();
        services.AddScoped<ISemanticConflictRepository, SemanticConflictRepository>();
        services.AddScoped<IPayloadValidator, JsonSchemaPayloadValidator>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ITransactionRunner>(sp => (ITransactionRunner)sp.GetRequiredService<IUnitOfWork>());
        services.AddScoped<IConflictRecovery>(sp => (IConflictRecovery)sp.GetRequiredService<IUnitOfWork>());
        services.AddScoped<IWorkClaimGate, WorkClaimGate>();
        services.AddScoped<IAgentGrantRepository, AgentGrantRepository>();
        services.AddScoped<IAgentCredentialRepository, AgentCredentialRepository>();
        services.AddScoped<IAgentExecutionMetadataRepository, AgentExecutionMetadataRepository>();
        services.AddScoped<IContextPackageRepository, ContextPackageRepository>();
        services.AddScoped<IIntegrationRepository, IntegrationRepository>();
        services.AddScoped<IInboundEventRepository, InboundEventRepository>();
        services.AddScoped<ITransactionalOutbox, TransactionalOutbox>();
        services.AddScoped<IOutboxStore, EfOutboxStore>();
        services.AddScoped<IArchiveJobRepository, ArchiveJobRepository>();
        services.AddScoped<ISecretHasher, Pbkdf2SecretHasher>();

        // Access tokens are stateless and validated on every authenticated request, so the service is a
        // singleton keyed by the configured signing secret (SRS TEN-007).
        services.AddSingleton<IAccessTokenService>(serviceProvider =>
        {
            var configuration = serviceProvider.GetRequiredService<IConfiguration>();
            var signingKey = configuration["Auth:SigningKey"]
                ?? throw new InvalidOperationException("Configuration 'Auth:SigningKey' is required to issue access tokens.");
            return new HmacAccessTokenService(signingKey);
        });
        services.AddSingleton<ISecretProtector>(serviceProvider => new AesSecretProtector(
            serviceProvider.GetRequiredService<IConfiguration>()["Auth:SigningKey"]
                ?? throw new InvalidOperationException("Configuration 'Auth:SigningKey' is required to keep secrets.")));

        // Object storage and content inspection are stateless adapters registered as singletons so
        // integration tests can swap them for in-memory fakes via ConfigureTestServices.
        services.AddSingleton<IObjectStorage, S3ObjectStorage>();
        services.AddSingleton<IQuarantineStore, S3QuarantineStore>();
        services.AddSingleton<IContentInspector, ContentInspector>();
        services.AddSingleton<DevWeave.Application.Platform.IPlatformFigures, DevWeave.Infrastructure.Platform.PlatformFiguresReader>();
        services.AddSingleton<IRepositoryReferenceAdapter, GitHubReferenceAdapter>();
        services.AddScoped<IExternalWorkspaceProvider, ExternalWorkspaceProvider>();

        return services;
    }
}
