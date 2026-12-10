using DevWeave.Domain.Activities;
using DevWeave.Domain.Archives;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Commercial;
using DevWeave.Domain.Artifacts;
using DevWeave.Domain.Common;
using DevWeave.Domain.Evidence;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using Microsoft.EntityFrameworkCore;

namespace DevWeave.Infrastructure.Persistence;

public sealed class DevWeaveDbContext : DbContext
{
    public DevWeaveDbContext(DbContextOptions<DevWeaveDbContext> options)
        : base(options)
    {
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Principal> Principals => Set<Principal>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<SupportAccessGrant> SupportAccessGrants => Set<SupportAccessGrant>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectReference> ProjectReferences => Set<ProjectReference>();
    public DbSet<ProjectMembership> ProjectMemberships => Set<ProjectMembership>();
    public DbSet<ProjectGrant> ProjectGrants => Set<ProjectGrant>();
    public DbSet<ProjectEvent> ProjectEvents => Set<ProjectEvent>();
    public DbSet<LifecycleProfile> LifecycleProfiles => Set<LifecycleProfile>();
    public DbSet<WorkItem> WorkItems => Set<WorkItem>();
    public DbSet<Milestone> Milestones => Set<Milestone>();
    public DbSet<MilestoneTransition> MilestoneTransitions => Set<MilestoneTransition>();
    public DbSet<WorkItemDependency> WorkItemDependencies => Set<WorkItemDependency>();
    public DbSet<WorkItemTransition> WorkItemTransitions => Set<WorkItemTransition>();
    public DbSet<PlanOutlineNode> PlanOutlineNodes => Set<PlanOutlineNode>();
    public DbSet<PlanWorkLink> PlanWorkLinks => Set<PlanWorkLink>();
    public DbSet<PlanExpansionProposal> PlanExpansionProposals => Set<PlanExpansionProposal>();
    public DbSet<WorkItemProposal> WorkItemProposals => Set<WorkItemProposal>();
    public DbSet<RelationProposal> RelationProposals => Set<RelationProposal>();
    public DbSet<KnowledgeQuestion> KnowledgeQuestions => Set<KnowledgeQuestion>();
    public DbSet<DevWeave.Domain.SourceControl.RepositoryConnection> RepositoryConnections => Set<DevWeave.Domain.SourceControl.RepositoryConnection>();
    public DbSet<DevWeave.Domain.SourceControl.SourceControlPolicy> SourceControlPolicies => Set<DevWeave.Domain.SourceControl.SourceControlPolicy>();
    public DbSet<DevWeave.Domain.SourceControl.SourceControlFinding> SourceControlFindings => Set<DevWeave.Domain.SourceControl.SourceControlFinding>();
    public DbSet<DevWeave.Domain.SourceControl.PullRequest> PullRequests => Set<DevWeave.Domain.SourceControl.PullRequest>();
    public DbSet<DevWeave.Domain.SourceControl.CommitCheck> CommitChecks => Set<DevWeave.Domain.SourceControl.CommitCheck>();
    public DbSet<DevWeave.Domain.Assistant.AssistantSettings> AssistantSettings => Set<DevWeave.Domain.Assistant.AssistantSettings>();
    public DbSet<DevWeave.Domain.Assistant.AssistantUsageRecord> AssistantUsage => Set<DevWeave.Domain.Assistant.AssistantUsageRecord>();
    public DbSet<InitialPlanProposal> InitialPlanProposals => Set<InitialPlanProposal>();
    public DbSet<KnowledgeItem> KnowledgeItems => Set<KnowledgeItem>();
    public DbSet<KnowledgeRevision> KnowledgeRevisions => Set<KnowledgeRevision>();
    public DbSet<SchemaDefinition> SchemaDefinitions => Set<SchemaDefinition>();
    public DbSet<KnowledgeTypeDefinition> KnowledgeTypeDefinitions => Set<KnowledgeTypeDefinition>();
    public DbSet<RelationType> RelationTypes => Set<RelationType>();
    public DbSet<Relationship> Relationships => Set<Relationship>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<AuditRecord> AuditLogs => Set<AuditRecord>();
    public DbSet<Artifact> Artifacts => Set<Artifact>();

    // Coordination
    public DbSet<CoordinationChannel> CoordinationChannels => Set<CoordinationChannel>();
    public DbSet<CoordinationMessage> CoordinationMessages => Set<CoordinationMessage>();
    public DbSet<CoordinationCursor> CoordinationCursors => Set<CoordinationCursor>();
    public DbSet<CoordinationEvent> CoordinationEvents => Set<CoordinationEvent>();
    public DbSet<ExecutionCampaign> ExecutionCampaigns => Set<ExecutionCampaign>();
    public DbSet<CampaignCodebasePin> CampaignCodebasePins => Set<CampaignCodebasePin>();
    public DbSet<PlanBaseline> PlanBaselines => Set<PlanBaseline>();
    public DbSet<PlanBaselineV2> PlanBaselineManifests => Set<PlanBaselineV2>();
    public DbSet<CodebaseTarget> CodebaseTargets => Set<CodebaseTarget>();
    public DbSet<ChangeSet> ChangeSets => Set<ChangeSet>();
    public DbSet<ParticipationOffer> ParticipationOffers => Set<ParticipationOffer>();
    public DbSet<IntegrationQueueItem> IntegrationQueueItems => Set<IntegrationQueueItem>();
    public DbSet<CoordinationKillSwitch> CoordinationKillSwitches => Set<CoordinationKillSwitch>();
    public DbSet<CommercialPlan> CommercialPlans => Set<CommercialPlan>();
    public DbSet<EntitlementRule> EntitlementRules => Set<EntitlementRule>();
    public DbSet<UsageObservation> UsageObservations => Set<UsageObservation>();
    public DbSet<TenantPlanAssignment> TenantPlanAssignments => Set<TenantPlanAssignment>();
    public DbSet<EntitlementDecision> EntitlementDecisions => Set<EntitlementDecision>();
    public DbSet<TenantTrainingPolicy> TenantTrainingPolicies => Set<TenantTrainingPolicy>();
    public DbSet<WorkPackage> WorkPackages => Set<WorkPackage>();
    public DbSet<WorkPackageDependency> WorkPackageDependencies => Set<WorkPackageDependency>();
    public DbSet<WorkPackageAssignment> WorkPackageAssignments => Set<WorkPackageAssignment>();
    public DbSet<WorkPackageWorkthrough> WorkPackageWorkthroughs => Set<WorkPackageWorkthrough>();
    public DbSet<TaskLease> TaskLeases => Set<TaskLease>();
    public DbSet<AgentRuntimeInstance> AgentRuntimeInstances => Set<AgentRuntimeInstance>();
    public DbSet<Evidence> Evidence => Set<Evidence>();
    public DbSet<AgentGrant> AgentGrants => Set<AgentGrant>();
    public DbSet<AgentCredential> AgentCredentials => Set<AgentCredential>();
    public DbSet<AgentExecutionMetadata> AgentExecutionMetadata => Set<AgentExecutionMetadata>();
    public DbSet<ContextPackage> ContextPackages => Set<ContextPackage>();
    public DbSet<RequirementChangeSet> RequirementChangeSets => Set<RequirementChangeSet>();
    public DbSet<ImpactAnalysisReport> ImpactAnalysisReports => Set<ImpactAnalysisReport>();
    public DbSet<PlanRebaseDecision> PlanRebaseDecisions => Set<PlanRebaseDecision>();
    public DbSet<SemanticConflict> SemanticConflicts => Set<SemanticConflict>();
    public DbSet<Integration> Integrations => Set<Integration>();
    public DbSet<InboundEvent> InboundEvents => Set<InboundEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ArchiveJob> ArchiveJobs => Set<ArchiveJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Applies all IEntityTypeConfiguration instances found in the Infrastructure assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DevWeaveDbContext).Assembly);
    }
}
