using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

// US 6.4 - Cau hinh bang tin noi bo
public sealed class InternalPostConfiguration
    : IEntityTypeConfiguration<InternalPost>
{
    public void Configure(
        EntityTypeBuilder<InternalPost> builder)
    {
        // 1. Ten bang
        builder.ToTable("InternalPosts");

        // 2. Khoa chinh
        builder.HasKey(post => post.Id);

        // 3. Tieu de bai dang
        builder.Property(post => post.Title)
            .IsRequired()
            .HasMaxLength(InternalPost.TitleMaxLength);

        // 4. Noi dung bai dang
        builder.Property(post => post.Content)
            .IsRequired()
            .HasMaxLength(InternalPost.ContentMaxLength);

        // 5. Duong dan hinh anh
        builder.Property(post => post.ImagePath)
            .HasMaxLength(InternalPost.ImagePathMaxLength)
            .IsRequired(false);

        // 6. Thong tin nguoi dang
        builder.Property(post => post.AuthorId)
            .IsRequired();

        builder.HasOne(post => post.Author)
            .WithMany()
            .HasForeignKey(post => post.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);

        // 7. Thong tin thoi gian va nguoi thao tac
        builder.Property(post => post.CreatedAt)
            .IsRequired();

        builder.Property(post => post.CreatedBy)
            .HasMaxLength(36);

        builder.Property(post => post.UpdatedBy)
            .HasMaxLength(36);

        // 8. Sap xep bai dang moi nhat
        builder.HasIndex(post => new
        {
            post.CreatedAt,
            post.Id
        })
        .IsDescending(true, true);

        // 9. Tim bai dang theo nguoi dang
        builder.HasIndex(post => post.AuthorId);
    }
}
