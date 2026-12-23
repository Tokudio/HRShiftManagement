using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class BadgeConfiguration : IEntityTypeConfiguration<Badge>
{
    public void Configure(EntityTypeBuilder<Badge> builder)
    {
        builder.ToTable("Badges", table =>
        {
            table.HasCheckConstraint("CK_Badges_RewardPoints", "[RewardPoints] > 0");
            table.HasCheckConstraint("CK_Badges_Name", "TRIM([Name]) <> ''");
        });
        builder.Property(b => b.Name).IsRequired().HasMaxLength(120);
        builder.Property(b => b.Description).IsRequired().HasMaxLength(1000);
        builder.Property(b => b.ImagePath).IsRequired().HasMaxLength(80).IsUnicode(false);
    }
}

public sealed class EmployeeBadgeConfiguration : IEntityTypeConfiguration<EmployeeBadge>
{
    internal const string UniqueAward = "IX_EmployeeBadges_UserId_BadgeId";

    public void Configure(EntityTypeBuilder<EmployeeBadge> builder)
    {
        builder.ToTable("EmployeeBadges", table =>
            table.HasCheckConstraint("CK_EmployeeBadges_AwardedPoints", "[AwardedPoints] > 0"));
        builder.Property(b => b.BadgeNameSnapshot).IsRequired().HasMaxLength(120);
        builder.Property(b => b.BadgeDescriptionSnapshot).IsRequired().HasMaxLength(1000);
        builder.Property(b => b.BadgeImageSnapshot).IsRequired().HasMaxLength(80).IsUnicode(false);
        builder.HasIndex(b => new { b.UserId, b.BadgeId }, UniqueAward).IsUnique();
        builder.HasIndex(b => new { b.UserId, b.AwardedAtUtc, b.Id }).IsDescending(false, true, true);
        builder.HasOne(b => b.User).WithMany().HasForeignKey(b => b.UserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Badge>().WithMany().HasForeignKey(b => b.BadgeId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<User>().WithMany().HasForeignKey(b => b.AwardedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
