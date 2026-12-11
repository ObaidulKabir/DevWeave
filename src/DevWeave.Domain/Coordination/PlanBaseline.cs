using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Coordination;

/// <summary>
/// A locked snapshot of approved revisions and dependencies that serves as the foundation 
/// for an execution campaign (SRS MCP-035).
/// </summary>
public sealed class PlanBaseline
{
    public BaselineId Id { get; }
    public TenantId TenantId { get; }
    public ProjectId ProjectId { get; }
    public string Goal { get; }
    public IReadOnlyList<Guid> ApprovedRevisionIds { get; }
    public IReadOnlyList<Guid> DependencyIds { get; }
    public IReadOnlyList<string> AcceptanceCriteria { get; }
    /// <summary>Counts the locks of a project: 1, 2, 3 and so on. What people read is <see cref="Label"/>.</summary>
    public int ExpectedPlanVersion { get; }
    public int Major { get; }
    public int Minor { get; }

    /// <summary>The version as people and agents read it, for example 2.1.</summary>
    public string Label => $"{Major}.{Minor}";

    public DateTimeOffset CreatedAt { get; }

    private PlanBaseline(
        BaselineId id,
        TenantId tenantId,
        ProjectId projectId,
        string goal,
        IReadOnlyList<Guid> approvedRevisionIds,
        IReadOnlyList<Guid> dependencyIds,
        IReadOnlyList<string> acceptanceCriteria,
        int expectedPlanVersion,
        int major,
        int minor,
        DateTimeOffset createdAt)
    {
        Id = id;
        TenantId = tenantId;
        ProjectId = projectId;
        Goal = goal;
        ApprovedRevisionIds = approvedRevisionIds;
        DependencyIds = dependencyIds;
        AcceptanceCriteria = acceptanceCriteria;
        ExpectedPlanVersion = expectedPlanVersion;
        Major = major;
        Minor = minor;
        CreatedAt = createdAt;
    }

    public static PlanBaseline Lock(
        TenantId tenantId,
        ProjectId projectId,
        string goal,
        IReadOnlyList<Guid> approvedRevisionIds,
        IReadOnlyList<Guid> dependencyIds,
        IReadOnlyList<string> acceptanceCriteria,
        int expectedPlanVersion,
        int? major = null,
        int minor = 0)
    {
        return new PlanBaseline(
            BaselineId.New(),
            tenantId,
            projectId,
            goal,
            approvedRevisionIds,
            dependencyIds,
            acceptanceCriteria,
            expectedPlanVersion,
            major ?? expectedPlanVersion,
            minor,
            DateTimeOffset.UtcNow);
    }

    /// <summary>The number of the version that follows this one.</summary>
    public (int Major, int Minor) Next(PlanVersionKind kind) =>
        kind == PlanVersionKind.Minor ? (Major, Minor + 1) : (Major + 1, 0);
}
