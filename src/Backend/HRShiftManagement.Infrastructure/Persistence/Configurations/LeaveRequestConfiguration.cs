using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class LeaveRequestConfiguration(bool isSqlServer) : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.ToTable("LeaveRequests", isSqlServer ? "dbo" : null, table =>
        {
            table.HasCheckConstraint("CK_LeaveRequests_TimeRange", "[EndTimeUtc] > [StartTimeUtc]");
            table.HasCheckConstraint("CK_LeaveRequests_Status", isSqlServer
                // So sánh nhị phân để phân biệt hoa thường. Độ dài byte loại cả chuỗi có dấu cách ở cuối.
                ? "([Status] COLLATE Latin1_General_100_BIN2 = N'Pending' AND DATALENGTH([Status]) = 14) OR " +
                    "([Status] COLLATE Latin1_General_100_BIN2 IN (N'Approved', N'Rejected') AND DATALENGTH([Status]) = 16)"
                : "[Status] COLLATE BINARY IN ('Pending', 'Approved', 'Rejected')");
        });

        builder.HasKey(request => request.Id);
        builder.Property(request => request.StartTimeUtc).HasPrecision(7);
        builder.Property(request => request.EndTimeUtc).HasPrecision(7);
        builder.Property(request => request.Reason).IsRequired().HasMaxLength(LeaveRequest.ReasonMaxLength);
        builder.Property(request => request.Status).IsRequired().HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(LeaveRequestStatus.Pending);
        builder.Property(request => request.CreatedBy).HasMaxLength(36);
        builder.Property(request => request.UpdatedBy).HasMaxLength(36);

        builder.HasOne(request => request.User)
            .WithMany()
            .HasForeignKey(request => request.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(request => new { request.UserId, request.CreatedAt, request.Id })
            .IsDescending(false, true, true);
        var overlapIndex = builder.HasIndex(request => new { request.UserId, request.Status, request.StartTimeUtc });
        if (isSqlServer)
            overlapIndex.IncludeProperties(request => request.EndTimeUtc);
    }
}
