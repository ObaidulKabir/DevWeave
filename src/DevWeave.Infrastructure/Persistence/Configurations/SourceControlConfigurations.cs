using DevWeave.Domain.Identity;
using DevWeave.Domain.Integrations;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;
using Microsoft.EntityFrameworkCore;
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
