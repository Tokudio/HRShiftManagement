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
                    ? "LEN(LTRIM(RTRIM([Content]))) > 0"
                    : "LENGTH(TRIM([Content])) > 0");
            table.HasCheckConstraint(
                "CK_Messages_Content_Length",
                isSqlServer
                    ? "LEN([Content]) <= 5000"
                    : "LENGTH([Content]) <= 5000");
        });

        builder.HasKey(m => m.Id);

        builder.Property(m => m.Content)
            .IsRequired()
            .HasMaxLength(Message.ContentMaxLength);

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

