using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class EmployeeSalaryRateConfiguration : IEntityTypeConfiguration<EmployeeSalaryRate>
{
    public void Configure(EntityTypeBuilder<EmployeeSalaryRate> builder)
    {
        builder.ToTable("EmployeeSalaryRates", table =>
        {
            table.HasCheckConstraint(
                "CK_EmployeeSalaryRates_HourlyRate",
                "[HourlyRate] > 0");
            table.HasCheckConstraint(
                "CK_EmployeeSalaryRates_EffectiveYear",
                "[EffectiveYear] >= 2000 AND [EffectiveYear] <= 2100");
            table.HasCheckConstraint(
                "CK_EmployeeSalaryRates_EffectiveMonth",
                "[EffectiveMonth] >= 1 AND [EffectiveMonth] <= 12");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.HourlyRate)
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(r => r.EffectiveYear).IsRequired();
        builder.Property(r => r.EffectiveMonth).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(36);
        builder.Property(r => r.UpdatedBy).HasMaxLength(36);

        builder.HasOne(r => r.User)
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(r => new { r.UserId, r.EffectiveYear, r.EffectiveMonth })
            .IsUnique()
            .HasDatabaseName("IX_EmployeeSalaryRates_UserId_EffectiveYear_EffectiveMonth");
    }
}

