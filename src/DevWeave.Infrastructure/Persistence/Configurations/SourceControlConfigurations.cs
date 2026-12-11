using System.Text.Json;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class RepositoryConnectionConfiguration : IEntityTypeConfiguration<RepositoryConnection>
{
    public void Configure(EntityTypeBuilder<RepositoryConnection> builder)
    {
        builder.ToTable("repository_connections");
        builder.HasKey(connection => connection.Id);
        builder.Property(connection => connection.Id).HasConversion(id => id.Value, value => new RepositoryConnectionId(value)).ValueGeneratedNever();
        builder.Property(connection => connection.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(connection => connection.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(connection => connection.Repository).HasMaxLength(255);
        builder.Property(connection => connection.ProtectedSecret).HasMaxLength(500);
        builder.Property(connection => connection.ConnectedBy).HasConversion(id => id.Value, value => new PrincipalId(value));
        builder.Ignore(connection => connection.IsConnected);
        builder.Ignore(connection => connection.IntegrationScope);
        builder.Ignore(connection => connection.CredentialReference);
        builder.Ignore(connection => connection.AllowedMetadataFields);
        builder.Property(connection => connection.IntegrationId)
            .HasConversion(new ValueConverter<IntegrationId, Guid>(id => id.Value, value => new IntegrationId(value)));
        builder.HasIndex(connection => connection.IntegrationId).IsUnique();
        builder.HasOne<Integration>().WithMany()
            .HasForeignKey(connection => connection.IntegrationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(connection => new { connection.TenantId, connection.ProjectId, connection.Repository }).IsUnique();
        builder.HasAlternateKey(connection => new { connection.Id, connection.TenantId, connection.ProjectId });
        builder.HasOne<Project>().WithMany()
            .HasForeignKey(connection => new { connection.ProjectId, connection.TenantId })
            .HasPrincipalKey(project => new { project.Id, project.TenantId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SourceControlPolicyConfiguration : IEntityTypeConfiguration<SourceControlPolicy>
{
    public void Configure(EntityTypeBuilder<SourceControlPolicy> builder)
    {
        builder.ToTable("source_control_policies");
        builder.HasKey(policy => policy.Id);
        builder.Property(policy => policy.Id).ValueGeneratedNever();
        builder.Property(policy => policy.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(policy => policy.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(policy => policy.ChangedBy).HasConversion(id => id.Value, value => new PrincipalId(value));
        builder.Property(policy => policy.Reason).HasMaxLength(SourceControlPolicy.MaxReason);
        // By name, so that a row can be read without this code: {"AgentPointers": "Watch"}.
        builder.Property(policy => policy.Modes).HasColumnType("jsonb").HasConversion(
            modes => Write(modes), json => Read(json),
            new ValueComparer<IReadOnlyDictionary<AgentControl, ControlMode>>(
                (one, other) => Write(one!) == Write(other!), modes => Write(modes).GetHashCode(StringComparison.Ordinal), modes => Read(Write(modes))));
        // Two people who change the same version cannot both win.
        builder.HasIndex(policy => new { policy.TenantId, policy.ProjectId, policy.Version }).IsUnique();
        builder.HasOne<Project>().WithMany()
            .HasForeignKey(policy => new { policy.ProjectId, policy.TenantId })
            .HasPrincipalKey(project => new { project.Id, project.TenantId })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static string Write(IReadOnlyDictionary<AgentControl, ControlMode> modes) =>
        JsonSerializer.Serialize(modes.OrderBy(entry => entry.Key).ToDictionary(entry => entry.Key.ToString(), entry => entry.Value.ToString()));

    private static IReadOnlyDictionary<AgentControl, ControlMode> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json)!.ToDictionary(entry => Enum.Parse<AgentControl>(entry.Key), entry => Enum.Parse<ControlMode>(entry.Value));
}

internal sealed class SourceControlFindingConfiguration : IEntityTypeConfiguration<SourceControlFinding>
{
    public void Configure(EntityTypeBuilder<SourceControlFinding> builder)
    {
        builder.ToTable("source_control_findings");
        builder.HasKey(finding => finding.Id);
        builder.Property(finding => finding.Id).ValueGeneratedNever();
        builder.Property(finding => finding.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(finding => finding.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(finding => finding.ConnectionId).HasConversion(id => id.Value, value => new RepositoryConnectionId(value));
        builder.Property(finding => finding.Control).HasConversion<int>();
        builder.Property(finding => finding.Mode).HasConversion<int>();
        builder.Property(finding => finding.Outcome).HasConversion<int>();
        builder.Property(finding => finding.Branch).HasMaxLength(255);
        builder.Property(finding => finding.CommitSha).HasMaxLength(64);
        builder.Property(finding => finding.WorkPackageId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new WorkPackageId(value.Value));
        builder.Property(finding => finding.LeaseId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new LeaseId(value.Value));
        builder.Property(finding => finding.AgentId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new PrincipalId(value.Value));
        builder.Property(finding => finding.Says).HasMaxLength(SourceControlFinding.MaxSays);
        builder.HasIndex(finding => new { finding.ConnectionId, finding.Control, finding.Branch, finding.CommitSha }).IsUnique();
        builder.HasIndex(finding => new { finding.TenantId, finding.ProjectId, finding.SeenAt });
        builder.HasOne<RepositoryConnection>().WithMany()
            .HasForeignKey(finding => new { finding.ConnectionId, finding.TenantId, finding.ProjectId })
            .HasPrincipalKey(connection => new { connection.Id, connection.TenantId, connection.ProjectId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequest>
{
    public void Configure(EntityTypeBuilder<PullRequest> builder)
    {
        builder.ToTable("pull_requests");
        builder.HasKey(pullRequest => pullRequest.Id);
        builder.Property(pullRequest => pullRequest.Id).ValueGeneratedNever();
        builder.Property(pullRequest => pullRequest.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(pullRequest => pullRequest.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(pullRequest => pullRequest.ConnectionId).HasConversion(id => id.Value, value => new RepositoryConnectionId(value));
        builder.Property(pullRequest => pullRequest.Title).HasMaxLength(PullRequest.MaxTitle);
        builder.Property(pullRequest => pullRequest.Branch).HasMaxLength(255);
        builder.Property(pullRequest => pullRequest.HeadSha).HasMaxLength(64);
        builder.Property(pullRequest => pullRequest.State).HasConversion<int>();
        builder.Property(pullRequest => pullRequest.WorkItemIds).HasColumnType("uuid[]");
        builder.HasIndex(pullRequest => new { pullRequest.ConnectionId, pullRequest.Number }).IsUnique();
        builder.HasIndex(pullRequest => new { pullRequest.TenantId, pullRequest.ProjectId });
        builder.HasOne<RepositoryConnection>().WithMany()
            .HasForeignKey(pullRequest => new { pullRequest.ConnectionId, pullRequest.TenantId, pullRequest.ProjectId })
            .HasPrincipalKey(connection => new { connection.Id, connection.TenantId, connection.ProjectId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CommitCheckConfiguration : IEntityTypeConfiguration<CommitCheck>
{
    public void Configure(EntityTypeBuilder<CommitCheck> builder)
    {
        builder.ToTable("commit_checks");
        builder.HasKey(check => check.Id);
        builder.Property(check => check.Id).ValueGeneratedNever();
        builder.Property(check => check.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(check => check.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(check => check.ConnectionId).HasConversion(id => id.Value, value => new RepositoryConnectionId(value));
        builder.Property(check => check.Sha).HasMaxLength(64);
        builder.Property(check => check.Suite).HasMaxLength(40);
        builder.Property(check => check.Name).HasMaxLength(CommitCheck.MaxName);
        builder.Property(check => check.Result).HasConversion<int>();
        builder.Property(check => check.Url).HasMaxLength(CommitCheck.MaxUrl);
        builder.HasIndex(check => new { check.ConnectionId, check.Sha, check.Suite, check.Name }).IsUnique();
        builder.HasIndex(check => new { check.TenantId, check.ProjectId, check.Sha });
        builder.HasOne<RepositoryConnection>().WithMany()
            .HasForeignKey(check => new { check.ConnectionId, check.TenantId, check.ProjectId })
            .HasPrincipalKey(connection => new { connection.Id, connection.TenantId, connection.ProjectId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
