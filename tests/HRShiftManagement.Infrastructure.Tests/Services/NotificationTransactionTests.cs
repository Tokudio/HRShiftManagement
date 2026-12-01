using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftAssignments;
using HRShiftManagement.Application.DTOs.Shifts;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public class NotificationTransactionTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);
    private static readonly TimeProvider Clock = new OvernightClock();

    [Fact]
    public async Task AssignRollsBackWhenNotificationInsertFails()
    {
        await using var fixture = new TestDatabaseFixture();
        var (shift, employee) = await SeedAsync(fixture);
        await RejectNotificationsAsync(fixture);
        var service = new ShiftAssignmentService(fixture.Context, fixture.CreateNotificationPublisher(Clock));

        await Assert.ThrowsAsync<DbUpdateException>(() => service.AssignAsync(new AssignEmployeesRequest
        {
            ShiftId = shift.Id,
            WorkDate = Today,
            EmployeeIds = [employee.Id]
        }));

        Assert.False(await fixture.Context.ShiftAssignments.AnyAsync());
        Assert.False(await fixture.Context.Notifications.AnyAsync());
    }

    [Fact]
    public async Task RemovalRollsBackWhenNotificationInsertFails()
    {
        await using var fixture = new TestDatabaseFixture();
        var (shift, employee) = await SeedAsync(fixture, Today);
        await RejectNotificationsAsync(fixture);
        var service = new ShiftAssignmentService(fixture.Context, fixture.CreateNotificationPublisher(Clock));

        await Assert.ThrowsAsync<DbUpdateException>(() => service.RemoveAsync(shift.Id, Today, employee.Id));

        Assert.True(await fixture.Context.ShiftAssignments.AnyAsync());
        Assert.False(await fixture.Context.Notifications.AnyAsync());
    }

    [Fact]
    public async Task TemplateUpdateRollsBackWhenNotificationInsertFails()
    {
        await using var fixture = new TestDatabaseFixture();
        var (shift, _) = await SeedAsync(fixture, Today);
        var originalName = shift.Name;
        await RejectNotificationsAsync(fixture);
        var service = new ShiftService(fixture.Context, fixture.CreateNotificationPublisher(Clock));

        await Assert.ThrowsAsync<ShiftConflictException>(() => service.UpdateAsync(shift.Id, ShorterOvernightShift()));

        var savedShift = await fixture.Context.Shifts.AsNoTracking().SingleAsync();
        Assert.Equal(originalName, savedShift.Name);
        Assert.Equal(new TimeOnly(6, 0), savedShift.EndTime);
        Assert.False(await fixture.Context.Notifications.AnyAsync());
    }

    [Fact]
    public async Task TemplateUpdateIncludesOvernightShiftStillInProgressAndSkipsCompletedShift()
    {
        await using var fixture = new TestDatabaseFixture();
        var previousNight = Today.AddDays(-1);
        var (shift, _) = await SeedAsync(fixture, Today.AddDays(-2), previousNight);
        var service = new ShiftService(fixture.Context, fixture.CreateNotificationPublisher(Clock));

        // Lúc 03:00, ca cũ vẫn đang diễn ra dù giờ kết thúc mới là 02:00.
        await service.UpdateAsync(shift.Id, ShorterOvernightShift());

        var notification = await fixture.Context.Notifications.SingleAsync();
        Assert.Equal(previousNight, notification.WorkDate);
        Assert.Equal(new TimeOnly(2, 0), notification.EndTime);
        Assert.Equal(NotificationType.ShiftUpdated, notification.Type);
    }

    [Fact]
    public async Task RemovalNotifiesForOngoingOvernightShiftAndSkipsCompletedShift()
    {
        await using var fixture = new TestDatabaseFixture();
        var previousNight = Today.AddDays(-1);
        var completed = Today.AddDays(-2);
        var (shift, employee) = await SeedAsync(fixture, completed, previousNight);
        var service = new ShiftAssignmentService(fixture.Context, fixture.CreateNotificationPublisher(Clock));

        Assert.True(await service.RemoveAsync(shift.Id, completed, employee.Id));
        Assert.True(await service.RemoveAsync(shift.Id, previousNight, employee.Id));

        var notification = await fixture.Context.Notifications.SingleAsync();
        Assert.Equal(previousNight, notification.WorkDate);
        Assert.Equal(NotificationType.ShiftUpdated, notification.Type);
        Assert.False(await fixture.Context.ShiftAssignments.AnyAsync());
    }

    private static async Task<(Shift Shift, User Employee)> SeedAsync(TestDatabaseFixture fixture, params DateOnly[] dates)
    {
        await fixture.InitializeAsync();
        var shift = new Shift
        {
            Id = Guid.NewGuid(),
            Name = "Ca đêm",
            StartTime = new TimeOnly(22, 0),
            EndTime = new TimeOnly(6, 0),
            MinEmployees = 1,
            MaxEmployees = 2
        };
        var employee = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Nhân viên thử nghiệm",
            Email = "employee@example.test",
            PasswordHash = "TestOnly"
        };
        fixture.Context.Shifts.Add(shift);
        fixture.Context.Users.Add(employee);
        fixture.Context.ShiftAssignments.AddRange(dates.Select(date => new ShiftAssignment
        {
            Id = Guid.NewGuid(),
            ShiftId = shift.Id,
            EmployeeId = employee.Id,
            WorkDate = date
        }));
        await fixture.Context.SaveChangesAsync();
        return (shift, employee);
    }

    private static Task RejectNotificationsAsync(TestDatabaseFixture fixture) =>
        fixture.Context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectNotification BEFORE INSERT ON Notifications
            BEGIN
                SELECT RAISE(ABORT, 'Lỗi ghi thông báo trong kiểm thử');
            END;
            """);

    private static ShiftRequest ShorterOvernightShift() => new()
    {
        Name = "Ca đêm điều chỉnh",
        StartTime = new TimeOnly(22, 0),
        EndTime = new TimeOnly(2, 0),
        ConfirmOvernight = true,
        MinEmployees = 1,
        MaxEmployees = 2
    };

    private sealed class OvernightClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 1, 14, 20, 0, 0, TimeSpan.Zero);
    }
}
