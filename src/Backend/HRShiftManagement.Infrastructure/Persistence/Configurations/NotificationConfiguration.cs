using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications", table =>
        {
            table.HasCheckConstraint("CK_Notifications_Type", "[Type] IN ('ShiftAssigned', 'ShiftUpdated')");
            table.HasCheckConstraint(
                "CK_Notifications_ReadState",
                "([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)");
        });
        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Title).IsRequired().HasMaxLength(150);
        builder.Property(notification => notification.Message).IsRequired().HasMaxLength(1000);
        builder.Property(notification => notification.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(notification => notification.ShiftName).IsRequired().HasMaxLength(100);
        builder.Property(notification => notification.WorkDate).HasColumnType("date");
        builder.Property(notification => notification.StartTime).HasColumnType("time(0)");
        builder.Property(notification => notification.EndTime).HasColumnType("time(0)");
        builder.Property(notification => notification.IsRead).HasDefaultValue(false);

        builder.HasOne(notification => notification.User)
            .WithMany()
            .HasForeignKey(notification => notification.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt, notification.Id })
            .IsDescending(false, true, true);
        builder.HasIndex(notification => notification.UserId, "IX_Notifications_UserId_Unread")
            .HasFilter("[IsRead] = 0");
    }
}
