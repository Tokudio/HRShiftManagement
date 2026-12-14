using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

// US 6.4 - Cau hinh bang luot thich bai dang
public sealed class InternalPostLikeConfiguration
    : IEntityTypeConfiguration<InternalPostLike>
{
    public void Configure(
        EntityTypeBuilder<InternalPostLike> builder)
    {
        // 1. Ten bang
        builder.ToTable("InternalPostLikes");

        // 2. Khoa chinh
        builder.HasKey(like => like.Id);

        // 3. Ma bai dang
        builder.Property(like => like.PostId)
            .IsRequired();

        // 4. Ma nguoi thich
        builder.Property(like => like.UserId)
            .IsRequired();

        // 5. Quan he voi bai dang
        builder.HasOne(like => like.Post)
            .WithMany()
            .HasForeignKey(like => like.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        // 6. Quan he voi nguoi dung
        builder.HasOne(like => like.User)
            .WithMany()
            .HasForeignKey(like => like.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // 7. Thoi gian thich
        builder.Property(like => like.CreatedAt)
            .IsRequired();

        builder.Property(like => like.CreatedBy)
            .HasMaxLength(36);

        // 8. Moi nguoi chi duoc thich mot bai mot lan
        builder.HasIndex(like => new
        {
            like.PostId,
            like.UserId
        })
        .IsUnique();

        // 9. Ho tro truy van luot thich theo nguoi dung
        builder.HasIndex(like => like.UserId);
    }
}
