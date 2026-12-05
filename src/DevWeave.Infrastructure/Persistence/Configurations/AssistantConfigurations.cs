using DevWeave.Domain.Assistant;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevWeave.Infrastructure.Persistence.Configurations;

internal sealed class AssistantSettingsConfiguration : IEntityTypeConfiguration<AssistantSettings>
{
    public void Configure(EntityTypeBuilder<AssistantSettings> builder)
    {
        builder.ToTable("assistant_settings");
        builder.HasKey(s => s.TenantId);
        builder.Property(s => s.TenantId).HasConversion(id => id.Value, value => new TenantId(value)).ValueGeneratedNever();
        builder.Property(s => s.MaxClassification).HasConversion<int>();
        builder.Property(s => s.AtLimit).HasConversion<int>();
        builder.Property(s => s.MonthlyBudgetUsd).HasPrecision(12, 2);
        builder.Property(s => s.DailyLimitPerPersonUsd).HasPrecision(12, 2);
        builder.Property(s => s.AssistantPrincipalId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new PrincipalId(value.Value));
        builder.Property(s => s.UpdatedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new PrincipalId(value.Value));
    }
}

internal sealed class AssistantUsageRecordConfiguration : IEntityTypeConfiguration<AssistantUsageRecord>
{
    public void Configure(EntityTypeBuilder<AssistantUsageRecord> builder)
    {
        builder.ToTable("assistant_usage");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasConversion(id => id.Value, value => new AssistantUsageRecordId(value)).ValueGeneratedNever();
        builder.Property(r => r.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        builder.Property(r => r.ProjectId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new ProjectId(value.Value));
        builder.Property(r => r.RequestedBy).HasConversion(id => id.Value, value => new PrincipalId(value));
        builder.Property(r => r.Purpose).HasMaxLength(50);
        builder.Property(r => r.Provider).HasMaxLength(50).HasDefaultValue("anthropic");
        builder.Property(r => r.Model).HasMaxLength(100);
        builder.Property(r => r.RateCard).HasMaxLength(150);
        builder.Property(r => r.FailedOverFrom).HasMaxLength(500);
        builder.Property(r => r.Outcome).HasConversion<int>();
        builder.Property(r => r.ProviderCostUsd).HasPrecision(18, 6);
        builder.Property(r => r.BilledUsd).HasPrecision(18, 6);
        builder.Property(r => r.MarginRate).HasPrecision(6, 4);
        builder.HasIndex(r => new { r.TenantId, r.StartedAt });
        builder.HasIndex(r => new { r.TenantId, r.RequestedBy, r.StartedAt });
    }
}
