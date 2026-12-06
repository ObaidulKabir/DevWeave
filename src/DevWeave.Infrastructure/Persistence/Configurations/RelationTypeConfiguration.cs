using DevWeave.Domain.Relations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class RelationTypeConfiguration : IEntityTypeConfiguration<RelationType>
{
    private static readonly ValueConverter<IReadOnlyCollection<string>, string[]> EndpointTypesConverter =
        new(
            ids => ids.ToArray(),
            value => (IReadOnlyCollection<string>)value);

    private static readonly ValueComparer<IReadOnlyCollection<string>> EndpointTypesComparer =
        new(
            (left, right) =>
                ReferenceEquals(left, right) ||
                (left != null && right != null && left.SequenceEqual(right, StringComparer.Ordinal)),
            ids => ids.Aggregate(17, (hash, id) => HashCode.Combine(hash, StringComparer.Ordinal.GetHashCode(id))),
            ids => ids.ToArray());

    public void Configure(EntityTypeBuilder<RelationType> builder)
    {
        builder.ToTable("relation_types");

        builder.HasKey(rt => rt.Id);

        builder.Property(rt => rt.Id)
            .HasConversion(
                id => id.Value,
                value => new RelationTypeId(value))
            .ValueGeneratedNever();

        builder.Property(rt => rt.Code)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(rt => rt.Name)
            .IsRequired()
            .HasMaxLength(200);

        // Endpoint-type whitelists are immutable, order-insensitive sets persisted as PostgreSQL
        // text[] (SRS REL-002). An empty array is a wildcard for that endpoint.
        builder.Property(rt => rt.AllowedSourceTypeIds)
            .HasConversion(EndpointTypesConverter, EndpointTypesComparer)
            .HasColumnType("text[]");

        builder.Property(rt => rt.AllowedTargetTypeIds)
            .HasConversion(EndpointTypesConverter, EndpointTypesComparer)
            .HasColumnType("text[]");

        builder.Property(rt => rt.WithinFamily)
            .IsRequired();

        builder.Property(rt => rt.Direction)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(rt => rt.Cardinality)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(rt => rt.Status)
            .HasConversion<int>()
            .IsRequired();

        builder.HasIndex(rt => rt.Code)
            .IsUnique();

        SeedCanonicalTypes(builder);
    }

    /// <summary>Seeds the platform's relations (SRS REL-003 and the design catalogue), with their endpoint rules.</summary>
    private static void SeedCanonicalTypes(EntityTypeBuilder<RelationType> builder) =>
        builder.HasData(RelationCatalogue.All.Select(relation => new
        {
            Id = RelationCatalogue.IdOf(relation),
            relation.Code,
            relation.Name,
            AllowedSourceTypeIds = (IReadOnlyCollection<string>)relation.Sources.ToArray(),
            AllowedTargetTypeIds = (IReadOnlyCollection<string>)relation.Targets.ToArray(),
            relation.WithinFamily,
            relation.Direction,
            Cardinality = RelationCardinality.ManyToMany,
            Status = RelationTypeStatus.Active,
        }));
}
