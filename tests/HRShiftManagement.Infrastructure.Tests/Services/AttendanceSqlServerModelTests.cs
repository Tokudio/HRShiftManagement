using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class AttendanceSqlServerModelTests
{
    [Fact]
    public void SqlServerModelPreservesAttendanceAndMatchesMigrationSnapshot()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(local);Database=AttendanceModelOnly;Integrated Security=True")
            .Options;
        using var db = new ApplicationDbContext(options);

        // Sinh DDL trong bộ nhớ để kiểm tra mapping. Test không mở kết nối SQL Server.
        var ddl = db.Database.GenerateCreateScript();

        Assert.Contains("CREATE TABLE [Attendances]", ddl);
        Assert.Matches(
            @"(?m)CONSTRAINT \[FK_Attendances_Users_UserId\] FOREIGN KEY \(\[UserId\]\) REFERENCES \[Users\] \(\[Id\]\),?\r?$",
            ddl);
        Assert.Contains("FOREIGN KEY ([ShiftAssignmentId]) REFERENCES [ShiftAssignments] ([Id]) ON DELETE SET NULL", ddl);
        Assert.Contains("UNIQUE INDEX [IX_Attendances_OriginalShiftAssignmentId] ON [Attendances] ([OriginalShiftAssignmentId])", ddl);
        Assert.Contains("UNIQUE INDEX [IX_Attendances_UserId_Open] ON [Attendances] ([UserId]) WHERE [CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] IS NULL", ddl);
        Assert.Contains("ON [Attendances] ([UserId], [CheckedInAtUtc] DESC, [Id] DESC)", ddl);
        Assert.Contains("([ScheduledEndUtc] > [ScheduledStartUtc])", ddl);
        Assert.Contains("([CheckedOutAtUtc] IS NULL OR ([CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] >= [CheckedInAtUtc]))", ddl);
        Assert.Contains("([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0)", ddl);
        Assert.Contains("([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [CheckedInAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)", ddl);
        Assert.Contains("([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId])", ddl);
        Assert.Contains("[AdjustmentStatus] IN ('None', 'ManualAdjusted', 'ExcusedAbsence', 'UnexcusedAbsence', 'Cancelled')", ddl);
        Assert.Contains("20261201133748_AddAttendance", db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
