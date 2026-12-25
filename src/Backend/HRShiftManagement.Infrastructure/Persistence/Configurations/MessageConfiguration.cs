using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class MessageConfiguration(bool isSqlServer) : IEntityTypeConfiguration<Message>
{
    public MessageConfiguration() : this(true) { }

    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("Messages", table =>
        {
            table.HasCheckConstraint(
                "CK_Messages_Content_NotEmpty",
                isSqlServer
                    ? "(LEN(LTRIM(RTRIM([Content]))) > 0 OR [StoredFileName] IS NOT NULL)"
                    : "(LENGTH(TRIM([Content])) > 0 OR [StoredFileName] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_Messages_Content_Length",
                isSqlServer
                    ? "LEN([Content]) <= 5000"
                    : "LENGTH([Content]) <= 5000");
            table.HasCheckConstraint(
                "CK_Messages_Attachment_Integrity",
                "([StoredFileName] IS NULL AND [OriginalFileName] IS NULL AND [ContentType] IS NULL AND [FileSizeBytes] IS NULL AND [IsImage] IS NULL) OR ([StoredFileName] IS NOT NULL AND [OriginalFileName] IS NOT NULL AND [ContentType] IS NOT NULL AND [FileSizeBytes] > 0 AND [FileSizeBytes] <= 10485760 AND [IsImage] IS NOT NULL)");
        });

        builder.HasKey(m => m.Id);

        builder.Property(m => m.Content)
            .IsRequired()
            .HasMaxLength(Message.ContentMaxLength);

        builder.Property(m => m.OriginalFileName)
            .HasMaxLength(Message.OriginalFileNameMaxLength);

        builder.Property(m => m.StoredFileName)
            .HasMaxLength(Message.StoredFileNameMaxLength);

        builder.Property(m => m.ContentType)
            .HasMaxLength(Message.ContentTypeMaxLength);

        builder.Property(m => m.FileSizeBytes);
        builder.Property(m => m.IsImage);
        builder.Ignore(m => m.HasAttachment);

        builder.Property(m => m.SentAtUtc).HasPrecision(7).IsRequired();
        builder.Property(m => m.CreatedAt).HasPrecision(7).IsRequired();
        builder.Property(m => m.UpdatedAt).HasPrecision(7);
        builder.Property(m => m.CreatedBy).HasMaxLength(36);
        builder.Property(m => m.UpdatedBy).HasMaxLength(36);

        builder.HasOne(m => m.Conversation)
            .WithMany(c => c.Messages)
            .HasForeignKey(m => m.ConversationId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(m => m.Sender)
            .WithMany()
            .HasForeignKey(m => m.SenderId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(m => new { m.ConversationId, m.SentAtUtc, m.Id })
            .HasDatabaseName("IX_Messages_ConversationId_SentAtUtc_Id");
    }
}

