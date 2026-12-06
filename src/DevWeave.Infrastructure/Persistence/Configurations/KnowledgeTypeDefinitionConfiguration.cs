using DevWeave.Domain.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class KnowledgeTypeDefinitionConfiguration : IEntityTypeConfiguration<KnowledgeTypeDefinition>
{
    public void Configure(EntityTypeBuilder<KnowledgeTypeDefinition> builder)
    {
        builder.ToTable("knowledge_type_definitions");
        builder.HasKey(type => type.TypeId);

        builder.Property(type => type.TypeId)
            .HasMaxLength(200)
            .ValueGeneratedNever();
        builder.Property(type => type.Owner)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(type => type.Description)
            .IsRequired()
            .HasMaxLength(1000);
        builder.Property(type => type.StorageKind)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(type => type.LifecyclePolicy)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(type => type.DefaultClassification)
            .HasConversion<int>()
            .IsRequired();
        builder.Property(type => type.IsCanonical)
            .IsRequired();
        builder.Property(type => type.MigrationStrategy)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(type => type.CreatedAt)
            .IsRequired();

        builder.HasIndex(type => type.IsCanonical);
        SeedCanonicalTypes(builder);
    }

    private static void SeedCanonicalTypes(EntityTypeBuilder<KnowledgeTypeDefinition> builder) =>
        builder.HasData(CanonicalKnowledgeCatalogue.Types.Select(type => new
        {
            type.TypeId,
            type.Owner,
            type.Description,
            type.StorageKind,
            type.LifecyclePolicy,
            type.DefaultClassification,
            type.IsCanonical,
            type.MigrationStrategy,
            type.CreatedAt,
        }));
}
