using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class KnowledgeQuestionConfiguration : IEntityTypeConfiguration<KnowledgeQuestion>
{
    public void Configure(EntityTypeBuilder<KnowledgeQuestion> builder)
    {
        builder.ToTable("knowledge_questions");
        builder.HasKey(q => q.Id);
        builder.Property(q => q.Id).HasConversion(id => id.Value, value => new KnowledgeQuestionId(value)).ValueGeneratedNever();
        builder.Property(q => q.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(q => q.ProjectId).HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(q => q.KnowledgeItemId).HasConversion(id => id.Value, value => new KnowledgeItemId(value));
        builder.Property(q => q.RevisionId).HasConversion(id => id.Value, value => new KnowledgeRevisionId(value));
        builder.Property(q => q.AskedBy).HasConversion(id => id.Value, value => new PrincipalId(value));
        builder.Property(q => q.AnsweredBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new PrincipalId(value.Value));
        builder.Property(q => q.Status).HasConversion<int>().IsConcurrencyToken();
        builder.Property(q => q.Field).HasMaxLength(KnowledgeQuestion.MaxFieldLength);
        builder.Property(q => q.Text).HasMaxLength(KnowledgeQuestion.MaxQuestionLength);
        builder.Property(q => q.Answer).HasMaxLength(KnowledgeQuestion.MaxAnswerLength);
        builder.HasIndex(q => new { q.TenantId, q.ProjectId, q.Status });
        builder.HasOne<KnowledgeItem>().WithMany()
            .HasForeignKey(q => new { q.KnowledgeItemId, q.TenantId, q.ProjectId })
            .HasPrincipalKey(i => new { i.Id, i.TenantId, i.ProjectId }).OnDelete(DeleteBehavior.Restrict);
    }
}
