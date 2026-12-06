using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class RelationProposalConfiguration : IEntityTypeConfiguration<RelationProposal>
{
    public void Configure(EntityTypeBuilder<RelationProposal> builder)
    {
        builder.ToTable("relation_proposals");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasConversion(id => id.Value, value => new RelationProposalId(value)).ValueGeneratedNever();
        builder.Property(p => p.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(p => p.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(p => p.SourceItemId).HasConversion(id => id.Value, value => new KnowledgeItemId(value));
        builder.Property(p => p.TargetItemId).HasConversion(id => id.Value, value => new KnowledgeItemId(value));
        // Logical pointers, like a work proposal's work item: the proposal stays readable whatever happens to the relationship.
        builder.Property(p => p.ReplacesRelationshipId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new RelationshipId(value.Value));
        builder.Property(p => p.ResolvedRelationshipId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new RelationshipId(value.Value));
        builder.Property(p => p.ProposedBy).HasConversion(id => id.Value, value => new PrincipalId(value));
        builder.Property(p => p.ReviewedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new PrincipalId(value.Value));
        builder.Property(p => p.Status).HasConversion<int>().IsConcurrencyToken();
        builder.Property(p => p.RelationTypeCode).HasMaxLength(100);
        builder.Property(p => p.Rationale).HasMaxLength(2000);
        builder.Property(p => p.Details).HasColumnType("jsonb");
        builder.Property(p => p.DecisionNote).HasMaxLength(2000);
        builder.HasIndex(p => new { p.TenantId, p.ProjectId, p.Status });
        builder.HasOne<KnowledgeItem>().WithMany()
            .HasForeignKey(p => new { p.SourceItemId, p.TenantId, p.ProjectId })
            .HasPrincipalKey(i => new { i.Id, i.TenantId, i.ProjectId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<KnowledgeItem>().WithMany()
            .HasForeignKey(p => new { p.TargetItemId, p.TenantId, p.ProjectId })
            .HasPrincipalKey(i => new { i.Id, i.TenantId, i.ProjectId }).OnDelete(DeleteBehavior.Restrict);
    }
}
