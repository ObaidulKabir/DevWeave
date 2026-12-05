using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class WorkItemProposalConfiguration : IEntityTypeConfiguration<WorkItemProposal>
{
    public void Configure(EntityTypeBuilder<WorkItemProposal> builder)
    {
        builder.ToTable("work_item_proposals");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasConversion(id => id.Value, value => new WorkItemProposalId(value)).ValueGeneratedNever();
        builder.Property(p => p.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(p => p.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(p => p.KnowledgeItemId).HasConversion(id => id.Value, value => new KnowledgeItemId(value));
        builder.Property(p => p.RevisionId).HasConversion(id => id.Value, value => new KnowledgeRevisionId(value));
        builder.Property(p => p.ResolvedWorkItemId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new WorkItemId(value.Value));
        builder.Property(p => p.ProposedBy).HasConversion(id => id.Value, value => new PrincipalId(value));
        builder.Property(p => p.ReviewedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new PrincipalId(value.Value));
        builder.Property(p => p.Status).HasConversion<int>().IsConcurrencyToken();
        builder.Property(p => p.Key).HasMaxLength(100);
        builder.Property(p => p.Title).HasMaxLength(200);
        builder.Property(p => p.Description).HasMaxLength(4000);
        builder.Property(p => p.DecisionNote).HasMaxLength(2000);
        builder.Property(p => p.DependsOnWorkItemIds).HasColumnType("uuid[]");
        builder.HasIndex(p => new { p.TenantId, p.ProjectId, p.Status });
        builder.HasOne<KnowledgeItem>().WithMany()
            .HasForeignKey(p => new { p.KnowledgeItemId, p.TenantId, p.ProjectId })
            .HasPrincipalKey(i => new { i.Id, i.TenantId, i.ProjectId }).OnDelete(DeleteBehavior.Restrict);
    }
}
