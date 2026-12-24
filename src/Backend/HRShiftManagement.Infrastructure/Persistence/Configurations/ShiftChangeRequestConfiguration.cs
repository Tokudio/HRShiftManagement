using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

internal static class ShiftChangeRequestConfiguration
{
    internal const string ActiveAssignmentIndex = "IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active";

    internal static void Configure(EntityTypeBuilder<ShiftChangeRequest> builder, bool isSqlServer)
    {
        builder.ToTable("ShiftChangeRequests", isSqlServer ? "dbo" : null, table =>
        {
            table.HasCheckConstraint("CK_ShiftChangeRequests_ScheduledTime", "[ScheduledEndUtc] > [ScheduledStartUtc]");
            table.HasCheckConstraint("CK_ShiftChangeRequests_ShiftAssignment",
                "[ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]");
            table.HasCheckConstraint("CK_ShiftChangeRequests_Status", isSqlServer
                // Độ dài byte loại dấu cách cuối mà phép so sánh chuỗi của SQL Server có thể bỏ qua.
                ? "([Status] COLLATE Latin1_General_100_BIN2 = N'Pending' AND DATALENGTH([Status]) = 14) OR " +
                    "([Status] COLLATE Latin1_General_100_BIN2 IN (N'Approved', N'Rejected') AND DATALENGTH([Status]) = 16)"
                : "[Status] COLLATE BINARY IN ('Pending', 'Approved', 'Rejected')");
        });

        builder.HasKey(request => request.Id);
        builder.Property(request => request.WorkDate).HasColumnType("date");
        builder.Property(request => request.ShiftName).IsRequired().HasMaxLength(100);
        builder.Property(request => request.ScheduledStartUtc).HasPrecision(7);
        builder.Property(request => request.ScheduledEndUtc).HasPrecision(7);
        builder.Property(request => request.Reason).IsRequired().HasMaxLength(ShiftChangeRequest.ReasonMaxLength);
        builder.Property(request => request.Status).IsRequired().HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(ShiftChangeRequestStatus.Pending);
        builder.Property(request => request.RejectionReason).HasMaxLength(ShiftChangeRequest.ReasonMaxLength);
        builder.Property(request => request.ReviewedAtUtc).HasPrecision(7);
        builder.Property(request => request.CreatedBy).HasMaxLength(36);
        builder.Property(request => request.UpdatedBy).HasMaxLength(36);

        builder.HasOne(request => request.User).WithMany().HasForeignKey(request => request.UserId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(request => request.ShiftAssignment).WithMany().HasForeignKey(request => request.ShiftAssignmentId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(request => request.ShiftAssignmentId);
        builder.HasIndex(request => new { request.UserId, request.CreatedAt, request.Id })
            .IsDescending(false, true, true);
        builder.HasIndex(request => request.OriginalShiftAssignmentId, ActiveAssignmentIndex)
            .IsUnique()
            .HasFilter(isSqlServer ? "[Status] IN (N'Pending', N'Approved')" : "[Status] IN ('Pending', 'Approved')");
    }
}
