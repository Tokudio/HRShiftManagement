using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class LeaveRequestSqlServerModelTests
{
    [Fact]
    public void SqlServerModelGeneratesExactLeaveRequestSchema()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(local);Database=LeaveRequestModelOnly;Integrated Security=True")
            .Options;
        using var db = new ApplicationDbContext(options);

        // Chỉ sinh DDL trong bộ nhớ, không kết nối SQL Server.
        var ddl = db.Database.GenerateCreateScript();
        var start = ddl.IndexOf("CREATE TABLE [dbo].[LeaveRequests]", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var table = ddl[start..ddl.IndexOf(");", start, StringComparison.Ordinal)];
        Assert.Contains("[Id] uniqueidentifier NOT NULL", table);
        Assert.Contains("[UserId] uniqueidentifier NOT NULL", table);
        Assert.Contains("[StartTimeUtc] datetime2(7) NOT NULL", table);
        Assert.Contains("[EndTimeUtc] datetime2(7) NOT NULL", table);
        Assert.Contains("[Reason] nvarchar(1000) NOT NULL", table);
        Assert.Contains("[Status] nvarchar(16) NOT NULL DEFAULT N'Pending'", table);
        Assert.Contains("[CreatedAt] datetime2 NOT NULL", table);
        Assert.Contains("[UpdatedAt] datetime2 NULL", table);
        Assert.Contains("[CreatedBy] nvarchar(36) NULL", table);
        Assert.Contains("[UpdatedBy] nvarchar(36) NULL", table);
        Assert.Contains("CONSTRAINT [PK_LeaveRequests] PRIMARY KEY ([Id])", table);
        Assert.Matches(
            @"(?m)CONSTRAINT \[FK_LeaveRequests_Users_UserId\] FOREIGN KEY \(\[UserId\]\) REFERENCES \[Users\] \(\[Id\]\),?\r?$",
            table);
        Assert.Contains("CONSTRAINT [CK_LeaveRequests_TimeRange] CHECK ([EndTimeUtc] > [StartTimeUtc])", table);
        Assert.Contains("CONSTRAINT [CK_LeaveRequests_Status] CHECK", table);
        Assert.Contains("[Status] COLLATE Latin1_General_100_BIN2 = N'Pending' AND DATALENGTH([Status]) = 14", table);
        Assert.Contains("[Status] COLLATE Latin1_General_100_BIN2 IN (N'Approved', N'Rejected') AND DATALENGTH([Status]) = 16", table);
        Assert.Contains("ON [dbo].[LeaveRequests] ([UserId], [CreatedAt] DESC, [Id] DESC)", ddl);
        Assert.Contains("ON [dbo].[LeaveRequests] ([UserId], [Status], [StartTimeUtc]) INCLUDE ([EndTimeUtc])", ddl);
        Assert.Contains("20261202021603_AddLeaveRequests", db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
