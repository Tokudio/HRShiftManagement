using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class ShiftChangeRequestSqlServerModelTests
{
    [Fact]
    public void SqlServerModelGeneratesShiftChangeRequestSchemaWithoutBaselineDrift()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=tcp:127.0.0.1,1;Database=ShiftChangeRequestModelOnly;Integrated Security=True")
            .Options;
        using var db = new ApplicationDbContext(options);

        // Sinh DDL trong bộ nhớ. Không mở kết nối SQL Server.
        var ddl = db.Database.GenerateCreateScript();
        var start = ddl.IndexOf("CREATE TABLE [dbo].[ShiftChangeRequests]", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var table = ddl[start..ddl.IndexOf(");", start, StringComparison.Ordinal)];
        foreach (var column in new[]
        {
            "[Id] uniqueidentifier NOT NULL",
            "[UserId] uniqueidentifier NOT NULL",
            "[OriginalShiftAssignmentId] uniqueidentifier NOT NULL",
            "[ShiftAssignmentId] uniqueidentifier NULL",
            "[WorkDate] date NOT NULL",
            "[ShiftName] nvarchar(100) NOT NULL",
            "[ScheduledStartUtc] datetime2(7) NOT NULL",
            "[ScheduledEndUtc] datetime2(7) NOT NULL",
            "[Reason] nvarchar(1000) NOT NULL",
            "[Status] nvarchar(16) NOT NULL DEFAULT N'Pending'",
            "[CreatedAt] datetime2 NOT NULL",
            "[UpdatedAt] datetime2 NULL",
            "[CreatedBy] nvarchar(36) NULL",
            "[UpdatedBy] nvarchar(36) NULL"
        })
            Assert.Contains(column, table);

        Assert.Contains("CONSTRAINT [PK_ShiftChangeRequests] PRIMARY KEY ([Id])", table);
        Assert.Matches(
            @"(?m)CONSTRAINT \[FK_ShiftChangeRequests_Users_UserId\] FOREIGN KEY \(\[UserId\]\) REFERENCES \[Users\] \(\[Id\]\),?\r?$",
            table);
        Assert.Contains("FOREIGN KEY ([ShiftAssignmentId]) REFERENCES [ShiftAssignments] ([Id]) ON DELETE SET NULL", table);
        Assert.Contains("FOREIGN KEY ([ShiftAssignmentId]) REFERENCES [ShiftAssignments] ([Id]) ON DELETE SET NULL",
            ddl[ddl.IndexOf("CREATE TABLE [Attendances]", StringComparison.Ordinal)..ddl.IndexOf("CREATE TABLE [dbo].[ShiftChangeRequests]", StringComparison.Ordinal)]);
        Assert.DoesNotContain("FOREIGN KEY ([OriginalShiftAssignmentId])", table);
        Assert.Contains("CHECK ([ScheduledEndUtc] > [ScheduledStartUtc])", table);
        Assert.Contains("CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId])", table);
        Assert.Contains("[Status] COLLATE Latin1_General_100_BIN2 = N'Pending' AND DATALENGTH([Status]) = 14", table);
        Assert.Contains("[Status] COLLATE Latin1_General_100_BIN2 IN (N'Approved', N'Rejected') AND DATALENGTH([Status]) = 16", table);
        Assert.Contains("ON [dbo].[ShiftChangeRequests] ([UserId], [CreatedAt] DESC, [Id] DESC)", ddl);
        Assert.Contains("CREATE INDEX [IX_ShiftChangeRequests_ShiftAssignmentId] ON [dbo].[ShiftChangeRequests] ([ShiftAssignmentId])", ddl);
        Assert.Contains("CREATE UNIQUE INDEX [IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active] " +
            "ON [dbo].[ShiftChangeRequests] ([OriginalShiftAssignmentId]) WHERE [Status] IN (N'Pending', N'Approved')", ddl);
        Assert.Contains("20261202090215_AddShiftChangeRequests", db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
