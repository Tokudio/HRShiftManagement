using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class AttendanceConfiguration : IEntityTypeConfiguration<Attendance>
{
    internal const string AssignmentIndex = "IX_Attendances_OriginalShiftAssignmentId";
    internal const string OpenAttendanceIndex = "IX_Attendances_UserId_Open";

    public void Configure(EntityTypeBuilder<Attendance> builder)
    {
        builder.ToTable("Attendances", table =>
        {
            table.HasCheckConstraint(
                "CK_Attendances_ScheduledTime",
                "[ScheduledEndUtc] > [ScheduledStartUtc]");
            table.HasCheckConstraint(
                "CK_Attendances_CheckedOutAt",
                "[CheckedOutAtUtc] IS NULL OR ([CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] >= [CheckedInAtUtc])");
            table.HasCheckConstraint(
                "CK_Attendances_ActualWorkingMinutes",
                "[ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0");
            table.HasCheckConstraint(
                "CK_Attendances_CheckOutState",
                "([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [CheckedInAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_Attendances_ShiftAssignment",
                "[ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]");
            table.HasCheckConstraint(
                "CK_Attendances_AdjustmentStatus",
                "[AdjustmentStatus] IN ('None', 'ManualAdjusted', 'ExcusedAbsence', 'UnexcusedAbsence', 'Cancelled')");
        });

        builder.HasKey(attendance => attendance.Id);
        builder.Property(attendance => attendance.WorkDate).HasColumnType("date");
        builder.Property(attendance => attendance.ShiftName).IsRequired().HasMaxLength(100);
        builder.Property(attendance => attendance.ScheduledStartUtc).HasPrecision(7);
        builder.Property(attendance => attendance.ScheduledEndUtc).HasPrecision(7);
        builder.Property(attendance => attendance.CheckedInAtUtc).HasPrecision(7);
        builder.Property(attendance => attendance.CheckedOutAtUtc).HasPrecision(7);
        builder.Property(attendance => attendance.AdjustmentStatus)
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(AttendanceAdjustmentStatus.None)
            .IsRequired();
        builder.Property(attendance => attendance.IsPaidLeave)
            .HasDefaultValue(false)
            .IsRequired();
        builder.Property(attendance => attendance.AdjustmentReason)
            .HasMaxLength(Attendance.AdjustmentReasonMaxLength);
        builder.Property(attendance => attendance.AdjustedAtUtc).HasPrecision(7);
        builder.Property(attendance => attendance.CreatedBy).HasMaxLength(36);
        builder.Property(attendance => attendance.UpdatedBy).HasMaxLength(36);

        builder.HasOne(attendance => attendance.User)
            .WithMany()
            .HasForeignKey(attendance => attendance.UserId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(attendance => attendance.ShiftAssignment)
            .WithMany()
            .HasForeignKey(attendance => attendance.ShiftAssignmentId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(attendance => attendance.OriginalShiftAssignmentId, AssignmentIndex).IsUnique();
        builder.HasIndex(attendance => attendance.UserId, OpenAttendanceIndex)
            .IsUnique()
            .HasFilter("[CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] IS NULL");
        builder.HasIndex(attendance => new { attendance.UserId, attendance.CheckedInAtUtc, attendance.Id })
            .IsDescending(false, true, true);
    }
}
