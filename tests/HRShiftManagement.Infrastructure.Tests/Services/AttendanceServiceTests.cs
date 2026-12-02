using HRShiftManagement.Application.Common;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class AttendanceServiceTests : IAsyncLifetime
{
    private static readonly DateOnly WorkDate = new(2027, 1, 15);
    private static readonly DateTimeOffset Start = Utc(2);
    private static readonly DateTimeOffset End = Utc(10);
    private static readonly DateTimeOffset OvernightEnd = Utc(23);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly TestDatabaseFixture _fixture = new();
    private readonly TestClock _clock = new();
    private readonly User _employee = NewEmployee();
    private readonly User _otherEmployee = NewEmployee();
    private ApplicationDbContext Db => _fixture.Context;
    private AttendanceService Service => new(Db, _clock);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        Db.Users.AddRange(_employee, _otherEmployee);
        await Db.SaveChangesAsync(Ct);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync().AsTask();

    [Fact]
    public async Task CheckInAtStartUsesServerTimeAndPersistsSnapshot()
    {
        var assignment = await AddAssignmentAsync(_employee);

        var result = await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        var saved = await Db.Attendances.AsNoTracking().SingleAsync(Ct);

        Assert.Equal("CheckedIn", result.Status);
        Assert.Equal(Start, result.CheckedInAtUtc);
        Assert.Equal(Start, result.ScheduledStartUtc);
        Assert.Equal(End, result.ScheduledEndUtc);
        Assert.Equal(TimeSpan.Zero, result.CheckedInAtUtc.Offset);
        Assert.Equal(_employee.Id, saved.UserId);
        Assert.Equal(assignment.Id, saved.OriginalShiftAssignmentId);
        Assert.Equal(assignment.Id, saved.ShiftAssignmentId);
        Assert.Equal(WorkDate, saved.WorkDate);
        Assert.Equal(assignment.Shift.Name, saved.ShiftName);
        Assert.Equal(Start.UtcDateTime, saved.CreatedAt);
        Assert.Equal(_employee.Id.ToString(), saved.CreatedBy);
        Assert.Null(saved.CheckedOutAtUtc);
        Assert.Null(saved.ActualWorkingMinutes);
        Assert.Empty(Db.ChangeTracker.Entries<Attendance>());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task CheckInRejectsTimesOutsideWindow(int boundary)
    {
        var assignment = await AddAssignmentAsync(_employee);
        _clock.Now = boundary < 0 ? Start.AddTicks(-1) : End.AddTicks(boundary);

        await Assert.ThrowsAsync<AttendanceConflictException>(() => Service.CheckInAsync(_employee.Id, assignment.Id, Ct));
        Assert.False(await Db.Attendances.AnyAsync(Ct));
    }

    [Fact]
    public async Task CheckInRequiresAnActiveEmployee()
    {
        var assignment = await AddAssignmentAsync(_employee);
        _employee.Status = UserStatus.Locked;
        await Db.SaveChangesAsync(Ct);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service.CheckInAsync(_employee.Id, assignment.Id, Ct));
        Assert.False(await Db.Attendances.AnyAsync(Ct));
    }

    [Fact]
    public async Task CheckInCannotFindUnknownOrForeignAssignment()
    {
        var assignment = await AddAssignmentAsync(_otherEmployee);

        var missing = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CheckInAsync(_employee.Id, Guid.NewGuid(), Ct));
        var foreign = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CheckInAsync(_employee.Id, assignment.Id, Ct));
        Assert.Equal(missing.Message, foreign.Message);
        Assert.False(await Db.Attendances.AnyAsync(Ct));
    }

    [Fact]
    public async Task CheckInRejectsAnAssignmentThatHasAlreadyBeenClosed()
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        await Service.CheckOutAsync(_employee.Id, assignment.Id, Ct);

        await Assert.ThrowsAsync<AttendanceConflictException>(() => Service.CheckInAsync(_employee.Id, assignment.Id, Ct));
        Assert.Equal(1, await Db.Attendances.CountAsync(Ct));
    }

    [Fact]
    public async Task CheckInRejectsASecondOpenAttendance()
    {
        var first = await AddAssignmentAsync(_employee);
        var second = await AddAssignmentAsync(_employee);
        await Service.CheckInAsync(_employee.Id, first.Id, Ct);

        await Assert.ThrowsAsync<AttendanceConflictException>(() => Service.CheckInAsync(_employee.Id, second.Id, Ct));
        Assert.Equal(first.Id, (await Db.Attendances.AsNoTracking().SingleAsync(Ct)).OriginalShiftAssignmentId);
    }

    [Fact]
    public async Task OvernightAssignmentCanBeCheckedInAfterLocalMidnight()
    {
        var assignment = await AddAssignmentAsync(_employee, overnight: true);
        _clock.Now = Utc(18, 30);

        var current = await Service.GetCurrentAsync(_employee.Id, Ct);
        var eligible = Assert.Single(current.EligibleShifts);
        Assert.Equal(assignment.Id, eligible.ShiftAssignmentId);
        Assert.Equal(OvernightEnd, eligible.ScheduledEndUtc);

        var attendance = await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        Assert.Equal(WorkDate, attendance.WorkDate);
        Assert.Equal(Utc(15), attendance.ScheduledStartUtc);
        Assert.Equal(OvernightEnd, attendance.ScheduledEndUtc);
        Assert.Equal(_clock.Now, attendance.CheckedInAtUtc);
    }

    [Fact]
    public async Task CheckInPersistenceFailureLeavesDatabaseAndChangeTrackerClean()
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectAttendance BEFORE INSERT ON Attendances
            BEGIN
                SELECT RAISE(ABORT, 'Test attendance insert failure');
            END
            """, Ct);

        await Assert.ThrowsAsync<DbUpdateException>(() => Service.CheckInAsync(_employee.Id, assignment.Id, Ct));
        Assert.False(await Db.Attendances.AnyAsync(Ct));
        Assert.Empty(Db.ChangeTracker.Entries<Attendance>());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(59, 0)]
    [InlineData(120, 2)]
    [InlineData(125, 2)]
    [InlineData(32430, 540)]
    public async Task CheckOutStoresUtcTimeWholeMinutesAndAuditFields(int elapsedSeconds, int expectedMinutes)
    {
        var assignment = await AddAssignmentAsync(_employee);
        var checkedIn = await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        _clock.Now = Start.AddSeconds(elapsedSeconds);

        var result = await Service.CheckOutAsync(_employee.Id, assignment.Id, Ct);
        var saved = await Db.Attendances.AsNoTracking().SingleAsync(Ct);

        Assert.Equal(checkedIn.Id, result.Id);
        Assert.Equal("CheckedOut", result.Status);
        Assert.Equal(_clock.Now, result.CheckedOutAtUtc);
        Assert.Equal(TimeSpan.Zero, result.CheckedOutAtUtc!.Value.Offset);
        Assert.Equal(expectedMinutes, result.ActualWorkingMinutes);
        Assert.Equal(_clock.Now.UtcDateTime, saved.CheckedOutAtUtc);
        Assert.Equal(expectedMinutes, saved.ActualWorkingMinutes);
        Assert.Equal(_clock.Now.UtcDateTime, saved.UpdatedAt);
        Assert.Equal(_employee.Id.ToString(), saved.UpdatedBy);
        Assert.Equal(Start.UtcDateTime, saved.CheckedInAtUtc);
    }

    [Fact]
    public async Task CheckOutRejectsOwnAssignmentWithoutCheckIn()
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Assert.ThrowsAsync<AttendanceConflictException>(() => Service.CheckOutAsync(_employee.Id, assignment.Id, Ct));
        Assert.False(await Db.Attendances.AnyAsync(Ct));
    }

    [Fact]
    public async Task RepeatedCheckOutDoesNotOverwriteTheOriginalResult()
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        _clock.Now = Start.AddMinutes(10);
        var first = await Service.CheckOutAsync(_employee.Id, assignment.Id, Ct);
        _clock.Now = Start.AddMinutes(20);

        await Assert.ThrowsAsync<AttendanceConflictException>(() => Service.CheckOutAsync(_employee.Id, assignment.Id, Ct));

        var current = await Service.GetCurrentAsync(_employee.Id, Ct);
        Assert.Equal(first, current.LastCheckedOutAttendance);
        Assert.Null(current.OpenAttendance);
        Assert.Empty(current.EligibleShifts);
    }

    [Fact]
    public async Task CheckOutCannotFindForeignAttendance()
    {
        var assignment = await AddAssignmentAsync(_otherEmployee);
        await Service.CheckInAsync(_otherEmployee.Id, assignment.Id, Ct);

        var missing = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CheckOutAsync(_employee.Id, Guid.NewGuid(), Ct));
        var foreign = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CheckOutAsync(_employee.Id, assignment.Id, Ct));
        Assert.Equal(missing.Message, foreign.Message);
        Assert.Null((await Db.Attendances.AsNoTracking().SingleAsync(Ct)).CheckedOutAtUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckOutRejectsClockReversalOrDurationBeyondIntRange(bool beyondRange)
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        _clock.Now = beyondRange ? Start.AddMinutes((long)int.MaxValue + 1) : Start.AddTicks(-1);

        await Assert.ThrowsAsync<AttendanceConflictException>(() => Service.CheckOutAsync(_employee.Id, assignment.Id, Ct));
        var saved = await Db.Attendances.AsNoTracking().SingleAsync(Ct);
        Assert.Null(saved.CheckedOutAtUtc);
        Assert.Null(saved.ActualWorkingMinutes);
    }

    [Fact]
    public async Task OvernightCheckOutWorksAfterLocalMidnightAndAfterShiftEnd()
    {
        var assignment = await AddAssignmentAsync(_employee, overnight: true);
        _clock.Now = Utc(16);
        var checkedIn = await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        _clock.Now = OvernightEnd.AddHours(1);

        var current = await Service.GetCurrentAsync(_employee.Id, Ct);
        Assert.Equal(checkedIn, current.OpenAttendance);
        Assert.Empty(current.EligibleShifts);

        var result = await Service.CheckOutAsync(_employee.Id, assignment.Id, Ct);
        Assert.Equal(480, result.ActualWorkingMinutes);
        Assert.Equal(_clock.Now, result.CheckedOutAtUtc);
        Assert.Equal(WorkDate, result.WorkDate);
    }

    [Fact]
    public async Task RemovedAssignmentCanStillBeCheckedOutAndKeptInHistory()
    {
        var assignment = await AddAssignmentAsync(_employee);
        var checkedIn = await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        Db.ChangeTracker.Clear();
        await Db.ShiftAssignments.Where(item => item.Id == assignment.Id).ExecuteDeleteAsync(Ct);
        _clock.Now = Start.AddHours(7);

        var detached = await Db.Attendances.AsNoTracking().SingleAsync(Ct);
        Assert.Null(detached.ShiftAssignmentId);
        Assert.Equal(assignment.Id, detached.OriginalShiftAssignmentId);
        Assert.Equal(checkedIn, (await Service.GetCurrentAsync(_employee.Id, Ct)).OpenAttendance);
        var checkedOut = await Service.CheckOutAsync(_employee.Id, assignment.Id, Ct);
        Assert.Equal("CheckedOut", checkedOut.Status);
        Assert.Equal(420, checkedOut.ActualWorkingMinutes);
        Assert.Equal(checkedOut, Assert.Single((await Service.GetHistoryAsync(_employee.Id, 1, 20, Ct)).Items));
    }

    [Fact]
    public async Task ShiftTemplateChangesDoNotChangeAttendanceSnapshot()
    {
        var assignment = await AddAssignmentAsync(_employee);
        var checkedIn = await Service.CheckInAsync(_employee.Id, assignment.Id, Ct);
        assignment.Shift.Name = "Ca đã đổi tên";
        assignment.Shift.StartTime = new TimeOnly(8, 0);
        assignment.Shift.EndTime = new TimeOnly(18, 0);
        await Db.SaveChangesAsync(Ct);

        var current = await Service.GetCurrentAsync(_employee.Id, Ct);
        Assert.Equal(checkedIn, current.OpenAttendance);
        Assert.Equal(checkedIn, Assert.Single((await Service.GetHistoryAsync(_employee.Id, 1, 20, Ct)).Items));
    }

    [Fact]
    public async Task CurrentShowsOnlyEligibleAssignmentsOfTheCurrentEmployee()
    {
        var eligible = await AddAssignmentAsync(_employee);
        await AddAssignmentAsync(_otherEmployee);
        await AddAssignmentAsync(_employee, overnight: true);
        await AddAssignmentAsync(_employee, workDate: WorkDate.AddDays(1));

        var current = await Service.GetCurrentAsync(_employee.Id, Ct);
        Assert.Equal(eligible.Id, Assert.Single(current.EligibleShifts).ShiftAssignmentId);
        Assert.Null(current.OpenAttendance);
        Assert.Null(current.LastCheckedOutAttendance);
    }

    [Fact]
    public async Task HistoryPaginatesOnlyOwnAttendanceWithStableTieBreaking()
    {
        var foreign = await AddAssignmentAsync(_otherEmployee);
        await Service.CheckInAsync(_otherEmployee.Id, foreign.Id, Ct);
        var first = await AddAssignmentAsync(_employee);
        var second = await AddAssignmentAsync(_employee);
        var later = await AddAssignmentAsync(_employee);
        var firstAttendance = await Service.CheckInAsync(_employee.Id, first.Id, Ct);
        await Service.CheckOutAsync(_employee.Id, first.Id, Ct);
        var secondAttendance = await Service.CheckInAsync(_employee.Id, second.Id, Ct);
        await Service.CheckOutAsync(_employee.Id, second.Id, Ct);
        _clock.Now = Start.AddSeconds(1);
        var laterAttendance = await Service.CheckInAsync(_employee.Id, later.Id, Ct);

        var page1 = await Service.GetHistoryAsync(_employee.Id, 1, 1, Ct);
        var page2 = await Service.GetHistoryAsync(_employee.Id, 2, 1, Ct);
        var page3 = await Service.GetHistoryAsync(_employee.Id, 3, 1, Ct);
        var page4 = await Service.GetHistoryAsync(_employee.Id, 4, 1, Ct);
        var tied = new[] { firstAttendance.Id, secondAttendance.Id }.OrderDescending().ToArray();

        Assert.Equal(laterAttendance, Assert.Single(page1.Items));
        Assert.Equal(tied[0], Assert.Single(page2.Items).Id);
        Assert.Equal(tied[1], Assert.Single(page3.Items).Id);
        Assert.Equal("CheckedOut", page3.Items[0].Status);
        Assert.True(page1.HasMore);
        Assert.True(page2.HasMore);
        Assert.False(page3.HasMore);
        Assert.Equal(4, page4.Page);
        Assert.Empty(page4.Items);
        Assert.False(page4.HasMore);
    }

    private async Task<ShiftAssignment> AddAssignmentAsync(User owner, bool overnight = false, DateOnly? workDate = null)
    {
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = owner.Id,
            WorkDate = workDate ?? WorkDate,
            Shift = new Shift
            {
                Id = Guid.NewGuid(),
                Name = $"Ca {Guid.NewGuid():N}",
                StartTime = overnight ? new TimeOnly(22, 0) : new TimeOnly(9, 0),
                EndTime = overnight ? new TimeOnly(6, 0) : new TimeOnly(17, 0),
                MinEmployees = 1,
                MaxEmployees = 5
            }
        };
        Db.ShiftAssignments.Add(assignment);
        await Db.SaveChangesAsync(Ct);
        return assignment;
    }

    private static User NewEmployee() => new()
    {
        Id = Guid.NewGuid(),
        FullName = "Nhân viên kiểm thử",
        Email = $"{Guid.NewGuid():N}@example.test",
        PasswordHash = "TestOnly",
        Role = UserRole.Employee,
        Status = UserStatus.Active
    };

    private static DateTimeOffset Utc(int hour, int minute = 0) =>
        new(2027, 1, 15, hour, minute, 0, TimeSpan.Zero);

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
