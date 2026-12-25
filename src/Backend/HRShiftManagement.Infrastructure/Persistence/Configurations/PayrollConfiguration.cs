using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class PayrollConfiguration : IEntityTypeConfiguration<Payroll>
{
    internal const string PeriodIndex = "IX_Payrolls_FromDate_ToDate_ConfirmedAtUtc";

    public void Configure(EntityTypeBuilder<Payroll> builder)
    {
        builder.ToTable("Payrolls", table =>
        {
            table.HasCheckConstraint("CK_Payrolls_Period", "[Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [FromDate] <= [ToDate] AND [PeriodEndExclusive] > [PeriodStart]");
            table.HasCheckConstraint("CK_Payrolls_Totals", "[TotalEmployees] > 0 AND [TotalWorkingMinutes] >= 0 AND CAST([TotalAmount] AS decimal(18,0)) >= 0");
            table.HasCheckConstraint("CK_Payrolls_Currency", "[Currency] = 'VND'");
        });
        builder.Property(p => p.FromDate).HasColumnType("date");
        builder.Property(p => p.ToDate).HasColumnType("date");
        builder.HasIndex(p => new { p.FromDate, p.ToDate, p.ConfirmedAtUtc }, PeriodIndex).IsDescending(true, true, true);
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
            table.HasCheckConstraint("CK_PayrollItems_Rate", "([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0) OR ([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0 AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100 AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12)");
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

public sealed class PayrollShiftEntryConfiguration : IEntityTypeConfiguration<PayrollShiftEntry>
{
    internal const string AssignmentUniqueIndex = "IX_PayrollShiftEntries_OriginalShiftAssignmentId";

    public void Configure(EntityTypeBuilder<PayrollShiftEntry> builder)
    {
        builder.ToTable("PayrollShiftEntries", table =>
        {
            table.HasCheckConstraint("CK_PayrollShiftEntries_Values", "[ValidWorkingMinutes] >= 0 AND CAST([RoundedHours] AS decimal(10,2)) >= 0 AND CAST([HourlyRate] AS decimal(18,2)) >= 0 AND CAST([Amount] AS decimal(18,0)) >= 0");
        });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.WorkDate).HasColumnType("date");
        builder.Property(e => e.RoundedHours).HasPrecision(10, 2);
        builder.Property(e => e.HourlyRate).HasPrecision(18, 2);
        builder.Property(e => e.Amount).HasPrecision(18, 0);
        builder.Property(e => e.AttendanceStatus).IsRequired().HasMaxLength(32);

        builder.HasIndex(e => e.OriginalShiftAssignmentId, AssignmentUniqueIndex).IsUnique();
        builder.HasIndex(e => new { e.PayrollId, e.UserId });

        builder.HasOne(e => e.Payroll).WithMany(p => p.ShiftEntries).HasForeignKey(e => e.PayrollId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(e => e.PayrollItem).WithMany().HasForeignKey(e => e.PayrollItemId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
