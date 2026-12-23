using HRShiftManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HRShiftManagement.Infrastructure.Persistence.Configurations;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("Conversations");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.CreatedAt).HasPrecision(7).IsRequired();
        builder.Property(c => c.UpdatedAt).HasPrecision(7);
        builder.Property(c => c.LastMessageAtUtc).HasPrecision(7);
        builder.Property(c => c.CreatedBy).HasMaxLength(36);
        builder.Property(c => c.UpdatedBy).HasMaxLength(36);

        builder.HasOne(c => c.Employee)
            .WithMany()
            .HasForeignKey(c => c.EmployeeId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(c => c.EmployeeId)
            .IsUnique()
            .HasDatabaseName("IX_Conversations_EmployeeId");

        builder.HasIndex(c => new { c.LastMessageAtUtc, c.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_Conversations_LastMessageAtUtc_Id");
    }
}

