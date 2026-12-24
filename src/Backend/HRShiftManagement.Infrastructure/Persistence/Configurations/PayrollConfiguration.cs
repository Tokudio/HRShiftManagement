using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class PayrollConfiguration : IEntityTypeConfiguration<Payroll>
{
    internal const string PeriodIndex = "IX_Payrolls_Year_Month";

    public void Configure(EntityTypeBuilder<Payroll> builder)
    {
        builder.ToTable("Payrolls", table =>
        {
            table.HasCheckConstraint("CK_Payrolls_Period", "[Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [PeriodEndExclusive] > [PeriodStart]");
            table.HasCheckConstraint("CK_Payrolls_Totals", "[TotalEmployees] > 0 AND [TotalWorkingMinutes] >= 0 AND CAST([TotalAmount] AS decimal(18,0)) >= 0");
            table.HasCheckConstraint("CK_Payrolls_Currency", "[Currency] = 'VND'");
        });
        builder.HasIndex(p => new { p.Year, p.Month }, PeriodIndex).IsUnique().IsDescending(true, true);
        builder.Property(p => p.TotalAmount).HasPrecision(18, 0);
        builder.Property(p => p.Currency).HasMaxLength(3).IsUnicode(false);
        builder.Property(p => p.PreviewHash).HasMaxLength(64).IsUnicode(false);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.ConfirmedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PayrollItemConfiguration : IEntityTypeConfiguration<PayrollItem>
{
    public void Configure(EntityTypeBuilder<PayrollItem> builder)
    {
        builder.ToTable("PayrollItems", table =>
        {
            table.HasCheckConstraint("CK_PayrollItems_Totals", "[TotalWorkingMinutes] >= 0 AND CAST([TotalSalary] AS decimal(18,0)) >= 0 AND [AttendanceCount] >= 0");
            table.HasCheckConstraint("CK_PayrollItems_Rate",
                "([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL\n"
                + "    AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0)\n"
                + "OR\n"
                + "([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0\n"
                + "    AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100\n"
                + "    AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12)");
        });
        builder.HasIndex(p => new { p.PayrollId, p.UserId }).IsUnique();
        builder.Property(p => p.EmployeeCodeSnapshot).HasMaxLength(24);
        builder.Property(p => p.FullNameSnapshot).HasMaxLength(200);
        builder.Property(p => p.HourlyRateSnapshot).HasPrecision(18, 2);
        builder.Property(p => p.TotalSalary).HasPrecision(18, 0);
        builder.HasOne(p => p.Payroll).WithMany(p => p.Items).HasForeignKey(p => p.PayrollId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<EmployeeSalaryRate>().WithMany().HasForeignKey(p => p.SalaryRateId).OnDelete(DeleteBehavior.NoAction);
    }
}
