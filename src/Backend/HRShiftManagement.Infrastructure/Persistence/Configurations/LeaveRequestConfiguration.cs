using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class LeaveRequestConfiguration(bool isSqlServer)
    : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        // ==========================================
        // 1. TEN BANG VA RANG BUOC
        // ==========================================

        builder.ToTable(
            "LeaveRequests",
            isSqlServer ? "dbo" : null,
            table =>
            {
                // Gio ket thuc phai sau gio bat dau
                table.HasCheckConstraint(
                    "CK_LeaveRequests_TimeRange",
                    "[EndTimeUtc] > [StartTimeUtc]");

                // Chi chap nhan 3 trang thai
                table.HasCheckConstraint(
                    "CK_LeaveRequests_Status",
                    isSqlServer
                        ? "([Status] COLLATE Latin1_General_100_BIN2 = N'Pending' AND DATALENGTH([Status]) = 14) OR " +
                          "([Status] COLLATE Latin1_General_100_BIN2 IN (N'Approved', N'Rejected') AND DATALENGTH([Status]) = 16)"
                        : "[Status] COLLATE BINARY IN ('Pending', 'Approved', 'Rejected')");
            });

        // ==========================================
        // 2. KHOA CHINH
        // ==========================================

        builder.HasKey(request => request.Id);

        // ==========================================
        // 3. THONG TIN DON NGHI PHEP - US 4.1
        // ==========================================

        builder.Property(request => request.StartTimeUtc)
            .HasPrecision(7);

        builder.Property(request => request.EndTimeUtc)
            .HasPrecision(7);

        builder.Property(request => request.Reason)
            .IsRequired()
            .HasMaxLength(LeaveRequest.ReasonMaxLength);

        builder.Property(request => request.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(16)
            .HasDefaultValue(LeaveRequestStatus.Pending);

        builder.Property(request => request.CreatedBy)
            .HasMaxLength(36);

        builder.Property(request => request.UpdatedBy)
            .HasMaxLength(36);

        // ==========================================
        // 4. THONG TIN XU LY DON - US 4.2
        // ==========================================

        // Ly do tu choi, chi co khi Manager tu choi don
        builder.Property(request => request.RejectionReason)
            .HasMaxLength(LeaveRequest.ReasonMaxLength)
            .IsRequired(false);

        // Thoi gian duyet hoac tu choi
        builder.Property(request => request.ReviewedAtUtc)
            .HasPrecision(7)
            .IsRequired(false);

        // ID Manager xu ly don
        builder.Property(request => request.ReviewedByUserId)
            .IsRequired(false);

        // ==========================================
        // 5. LIEN KET NHAN VIEN
        // ==========================================

        builder.HasOne(request => request.User)
            .WithMany()
            .HasForeignKey(request => request.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        // ==========================================
        // 6. INDEX
        // ==========================================

        builder.HasIndex(request => new
        {
            request.UserId,
            request.CreatedAt,
            request.Id
        })
        .IsDescending(false, true, true);

        var overlapIndex = builder.HasIndex(request => new
        {
            request.UserId,
            request.Status,
            request.StartTimeUtc
        });

        if (isSqlServer)
        {
            overlapIndex.IncludeProperties(
                request => request.EndTimeUtc);
        }
    }
}
