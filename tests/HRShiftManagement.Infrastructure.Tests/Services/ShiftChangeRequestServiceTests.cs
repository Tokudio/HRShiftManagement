using System.Data.Common;
using System.Text.Json;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftChangeRequests;
using HRShiftManagement.Application.DTOs.Shifts;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class ShiftChangeRequestServiceTests : IAsyncLifetime
{
    private static readonly DateOnly WorkDate = new(2027, 1, 15);
    private static readonly DateTimeOffset Start = new(2027, 1, 15, 2, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly ReadProbe _probe = new();
    private readonly TestDatabaseFixture _fixture;
    private readonly TestClock _clock = new();
    private readonly User _employee = NewEmployee();
    private readonly User _other = NewEmployee();

    public ShiftChangeRequestServiceTests() => _fixture = new(_probe);

    private ApplicationDbContext Db => _fixture.Context;
    private ShiftChangeRequestService Service => new(Db, _clock);
    private AttendanceService AttendanceService => new(Db, _clock);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        Db.Users.AddRange(_employee, _other);
        await Db.SaveChangesAsync(Ct);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync().AsTask();

    [Theory]
    [InlineData(9, 17, 2, 10)]
    [InlineData(22, 6, 15, 23)]
    public async Task CreatePersistsPendingSnapshotAndUtcAudit(int startHour, int endHour, int utcStart, int utcEnd)
    {
        var assignment = await AddAssignmentAsync(_employee, startHour, endHour);
        var result = await Service.CreateAsync(_employee.Id, Request(assignment.Id, "  Việc cá nhân  "), Ct);

        Assert.Equal("Pending", result.Status);
        Assert.Equal("Việc cá nhân", result.Reason);
        Assert.Equal(assignment.Id, result.OriginalShiftAssignmentId);
        Assert.Equal(assignment.Id, result.ShiftAssignmentId);
        Assert.Equal(WorkDate, result.WorkDate);
        Assert.Equal(assignment.Shift.Name, result.ShiftName);
        Assert.Equal(Start.UtcDateTime.Date.AddHours(utcStart), result.ScheduledStartUtc);
        Assert.Equal(Start.UtcDateTime.Date.AddHours(utcEnd), result.ScheduledEndUtc);
        Assert.Equal(_clock.Now.UtcDateTime, result.CreatedAt);
        Assert.Null(result.UpdatedAt);

        var saved = await Db.ShiftChangeRequests.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(result.Id, saved.Id);
        Assert.Equal(_employee.Id, saved.UserId);
        Assert.Equal(_employee.Id.ToString(), saved.CreatedBy);
        Assert.Equal(ShiftChangeRequestStatus.Pending, saved.Status);
        Assert.Equal(result.ScheduledStartUtc, saved.ScheduledStartUtc);
        Assert.Equal(result.ScheduledEndUtc, saved.ScheduledEndUtc);
        Assert.Equal(result.Reason, saved.Reason);

        var readBack = Assert.Single((await Service.GetMyRequestsAsync(_employee.Id, 1, 20, Ct)).Items);
        Assert.Equal(result, readBack);
        Assert.Equal(DateTimeKind.Utc, readBack.ScheduledStartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, readBack.ScheduledEndUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, readBack.CreatedAt.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    public async Task ReasonMustHaveContentAfterTrim(string? reason)
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(assignment.Id, reason), Ct));
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task ReasonLimitIsMeasuredAfterTrim()
    {
        var assignment = await AddAssignmentAsync(_employee);
        var reason = new string('ệ', 1000);
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(assignment.Id, reason + "ệ"), Ct));
        var result = await Service.CreateAsync(_employee.Id, Request(assignment.Id, "  " + reason + "  "), Ct);
        Assert.Equal(reason, result.Reason);
    }

    [Fact]
    public async Task AssignmentIdIsRequiredAndCannotBeEmpty()
    {
        foreach (var id in new Guid?[] { null, Guid.Empty })
            await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(id), Ct));
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task MissingAndForeignAssignmentsAreIndistinguishable()
    {
        var assignment = await AddAssignmentAsync(_other);
        var missing = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CreateAsync(_employee.Id, Request(Guid.NewGuid()), Ct));
        var foreign = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
        Assert.Equal(missing.Message, foreign.Message);
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task LockedEmployeeCannotCreateOrReadPersonalHistory()
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct);
        _employee.Status = UserStatus.Locked;
        await Db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service.GetMyRequestsAsync(_employee.Id, 1, 20, Ct));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task CannotCreateAtStartDuringOrAfterShift(int hoursFromStart)
    {
        var assignment = await AddAssignmentAsync(_employee);
        _clock.Now = Start.AddHours(hoursFromStart);
        await Assert.ThrowsAsync<ShiftChangeRequestConflictException>(
            () => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task NoMinimumNoticeBeyondBeingBeforeStart()
    {
        var assignment = await AddAssignmentAsync(_employee);
        _clock.Now = Start.AddTicks(-1);
        var result = await Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct);
        Assert.Equal(_clock.Now.UtcDateTime, result.CreatedAt);
    }

    [Fact]
    public async Task RechecksTimeAfterEligibilityReads()
    {
        var assignment = await AddAssignmentAsync(_employee);
        _probe.BeforeRequestRead = () =>
        {
            Assert.NotNull(Db.Database.CurrentTransaction);
            _clock.Now = Start;
        };

        await Assert.ThrowsAsync<ShiftChangeRequestConflictException>(
            () => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
        Assert.Null(_probe.BeforeRequestRead);
        Assert.Null(Db.Database.CurrentTransaction);
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingOpenOrClosedAttendanceBlocksTheSameAssignment(bool closed)
    {
        var assignment = await AddAssignmentAsync(_employee);
        _clock.Now = Start.AddMinutes(-20);
        await AttendanceService.CheckInAsync(_employee.Id, assignment.Id, Ct);
        if (closed)
            await AttendanceService.CheckOutAsync(_employee.Id, assignment.Id, Ct);

        // Hai cửa sổ đều mở, nên Check-in sớm là lý do duy nhất chặn đổi ca.
        var error = await Assert.ThrowsAsync<ShiftChangeRequestConflictException>(
            () => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
        Assert.Contains("chấm công", error.Message);
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task PendingRequestDoesNotBlockSubsequentCheckIn()
    {
        var assignment = await AddAssignmentAsync(_employee);
        var request = await Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct);
        _clock.Now = Start.AddMinutes(-10);
        var attendance = await AttendanceService.CheckInAsync(_employee.Id, assignment.Id, Ct);
        Assert.Equal(assignment.Id, attendance.ShiftAssignmentId);
        Assert.Equal("CheckedIn", attendance.Status);
        Assert.False(attendance.IsLate);
        Assert.Equal(ShiftChangeRequestStatus.Pending,
            (await Db.ShiftChangeRequests.AsNoTracking().SingleAsync(item => item.Id == request.Id, Ct)).Status);
    }

    [Theory]
    [InlineData(ShiftChangeRequestStatus.Pending)]
    [InlineData(ShiftChangeRequestStatus.Approved)]
    public async Task ExistingActiveRequestBlocksBothServiceAndDatabase(ShiftChangeRequestStatus status)
    {
        var assignment = await AddAssignmentAsync(_employee);
        var existing = await SeedRequestAsync(assignment, status);
        await Assert.ThrowsAsync<ShiftChangeRequestConflictException>(
            () => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));

        // Bỏ qua service trong fixture để kiểm tra unique index trên cả hai trạng thái.
        var duplicate = NewRequest(assignment);
        Db.ShiftChangeRequests.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => Db.SaveChangesAsync(Ct));
        Db.Entry(duplicate).State = EntityState.Detached;
        var only = await Db.ShiftChangeRequests.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(existing.Id, only.Id);
        Assert.Equal(status, only.Status);
    }

    [Fact]
    public async Task RejectedHistoryAllowsResubmissionAndOtherAssignmentsAreIndependent()
    {
        var assignment = await AddAssignmentAsync(_employee);
        var otherAssignment = await AddAssignmentAsync(_employee, 19, 21);
        var rejected = await SeedRequestAsync(assignment, ShiftChangeRequestStatus.Rejected);
        await SeedRequestAsync(assignment, ShiftChangeRequestStatus.Rejected);
        var retry = await Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct);
        var other = await Service.CreateAsync(_employee.Id, Request(otherAssignment.Id), Ct);

        Assert.Equal("Pending", retry.Status);
        Assert.Equal(otherAssignment.Id, other.OriginalShiftAssignmentId);
        Assert.Equal(2, await Db.ShiftChangeRequests.CountAsync(item => item.Status == ShiftChangeRequestStatus.Rejected, Ct));
        Assert.Equal(ShiftChangeRequestStatus.Rejected,
            (await Db.ShiftChangeRequests.AsNoTracking().SingleAsync(item => item.Id == rejected.Id, Ct)).Status);
    }

    [Fact]
    public async Task RequestWithUnrelatedAttendanceAndOverlappingLeaveChangesOnlyItsOwnTable()
    {
        var earlier = await AddAssignmentAsync(_employee);
        var target = await AddAssignmentAsync(_employee, 18, 22);
        _clock.Now = Start;
        await AttendanceService.CheckInAsync(_employee.Id, earlier.Id, Ct);
        Db.LeaveRequests.Add(new LeaveRequest(_employee.Id, Start.UtcDateTime.AddHours(8), Start.UtcDateTime.AddHours(15),
            "Việc kiểm thử", _clock.Now.UtcDateTime));
        Db.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(), UserId = _employee.Id, Title = "Ca kiểm thử", Message = "Thông báo kiểm thử",
            ShiftName = earlier.Shift.Name, Type = NotificationType.ShiftAssigned, WorkDate = WorkDate,
            StartTime = earlier.Shift.StartTime, EndTime = earlier.Shift.EndTime, CreatedAt = Start.UtcDateTime
        });
        await Db.SaveChangesAsync(Ct);
        var before = await BusinessSnapshotAsync();

        var result = await Service.CreateAsync(_employee.Id, Request(target.Id), Ct);
        Assert.Equal("Pending", result.Status);
        Assert.Equal(before, await BusinessSnapshotAsync());
        Assert.Equal(1, await Db.ShiftChangeRequests.CountAsync(Ct));
    }

    [Fact]
    public async Task TemplateEditAndAssignmentRemovalPreserveRequestSnapshot()
    {
        var assignment = await AddAssignmentAsync(_employee);
        var original = await Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct);
        var publisher = _fixture.CreateNotificationPublisher(_clock);
        var shifts = new ShiftService(Db, publisher);
        await shifts.UpdateAsync(assignment.ShiftId, new ShiftRequest
        {
            Name = "Mẫu đã cập nhật", StartTime = new(10, 0), EndTime = new(18, 0), MinEmployees = 1, MaxEmployees = 5
        }, Ct);

        var afterEdit = Assert.Single((await Service.GetMyRequestsAsync(_employee.Id, 1, 20, Ct)).Items);
        Assert.Equal(original, afterEdit);
        _clock.Now = Start.AddHours(1);
        var attendance = await AttendanceService.CheckInAsync(_employee.Id, assignment.Id, Ct);

        var assignments = new ShiftAssignmentService(Db, publisher);
        Assert.True(await assignments.RemoveAsync(assignment.ShiftId, WorkDate, _employee.Id, Ct));

        var afterRemoval = Assert.Single((await Service.GetMyRequestsAsync(_employee.Id, 1, 20, Ct)).Items);
        Assert.Equal(original with { ShiftAssignmentId = null }, afterRemoval);
        var keptAttendance = await Db.Attendances.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(attendance.Id, keptAttendance.Id);
        Assert.Equal(assignment.Id, keptAttendance.OriginalShiftAssignmentId);
        Assert.Null(keptAttendance.ShiftAssignmentId);
        Assert.False(await Db.ShiftAssignments.AnyAsync(Ct));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
    }

    [Fact]
    public async Task HistoryFiltersOwnerAndPaginatesStableDescendingOrder()
    {
        var own = await AddAssignmentAsync(_employee);
        var foreign = await AddAssignmentAsync(_other);
        var tiedA = await SeedRequestAsync(own, ShiftChangeRequestStatus.Rejected);
        var tiedB = await SeedRequestAsync(own, ShiftChangeRequestStatus.Rejected);
        _clock.Now = _clock.Now.AddMinutes(1);
        var latest = await SeedRequestAsync(own, ShiftChangeRequestStatus.Approved);
        await SeedRequestAsync(foreign, ShiftChangeRequestStatus.Pending);
        var tied = new[] { tiedA.Id, tiedB.Id }.OrderDescending().ToArray();

        var first = await Service.GetMyRequestsAsync(_employee.Id, 1, 2, Ct);
        Assert.True(first.HasMore);
        Assert.Equal(1, first.Page);
        Assert.Equal(new[] { latest.Id, tied[0] }, first.Items.Select(item => item.Id));
        Assert.Equal("Approved", first.Items[0].Status);
        var second = await Service.GetMyRequestsAsync(_employee.Id, 2, 2, Ct);
        Assert.False(second.HasMore);
        Assert.Equal(2, second.Page);
        Assert.Equal(tied[1], Assert.Single(second.Items).Id);
    }

    [Fact]
    public async Task HistoryCanBeEmptyEvenWhenOtherEmployeesHaveRequests()
    {
        var assignment = await AddAssignmentAsync(_other);
        await SeedRequestAsync(assignment, ShiftChangeRequestStatus.Pending);
        var result = await Service.GetMyRequestsAsync(_employee.Id, 1, 20, Ct);
        Assert.Empty(result.Items);
        Assert.False(result.HasMore);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(int.MaxValue, 100)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task InvalidHistoryPaginationIsRejected(int page, int pageSize)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service.GetMyRequestsAsync(_employee.Id, page, pageSize, Ct));
    }

    [Fact]
    public async Task InsertFailureRollsBackAndReleasesTransaction()
    {
        var assignment = await AddAssignmentAsync(_employee);
        await Db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectShiftChangeRequest AFTER INSERT ON ShiftChangeRequests
            BEGIN
                SELECT RAISE(ABORT, 'Test shift change insert failure');
            END
            """, Ct);
        await Assert.ThrowsAsync<DbUpdateException>(() => Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct));
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
        Assert.Empty(Db.ChangeTracker.Entries<ShiftChangeRequest>());
        Assert.Null(Db.Database.CurrentTransaction);

        await Db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectShiftChangeRequest;", Ct);
        Assert.Equal("Pending", (await Service.CreateAsync(_employee.Id, Request(assignment.Id), Ct)).Status);
    }

    [Fact]
    public async Task CancellationAfterTransactionStartLeavesNoIncompleteRequest()
    {
        var assignment = await AddAssignmentAsync(_employee);
        using var cancellation = new CancellationTokenSource();
        _probe.BeforeRequestRead = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service.CreateAsync(_employee.Id, Request(assignment.Id), cancellation.Token));
        Assert.False(await Db.ShiftChangeRequests.AnyAsync(Ct));
        Assert.Null(Db.Database.CurrentTransaction);
    }

    private async Task<string> BusinessSnapshotAsync() => JsonSerializer.Serialize(new
    {
        Users = await Db.Users.AsNoTracking().OrderBy(item => item.Id).ToListAsync(Ct),
        Assignments = await Db.ShiftAssignments.AsNoTracking().OrderBy(item => item.Id).ToListAsync(Ct),
        Attendance = await Db.Attendances.AsNoTracking().ToListAsync(Ct),
        Leave = await Db.LeaveRequests.AsNoTracking().ToListAsync(Ct),
        Notifications = await Db.Notifications.AsNoTracking().ToListAsync(Ct)
    });

    private async Task<ShiftAssignment> AddAssignmentAsync(User employee, int start = 9, int end = 17)
    {
        var shift = new Shift
        {
            Id = Guid.NewGuid(), Name = $"Ca kiểm thử {Guid.NewGuid():N}", StartTime = new(start, 0),
            EndTime = new(end, 0), MinEmployees = 1, MaxEmployees = 5, CreatedAt = _clock.Now.UtcDateTime
        };
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(), EmployeeId = employee.Id, Shift = shift, ShiftId = shift.Id, WorkDate = WorkDate,
            CreatedAt = _clock.Now.UtcDateTime
        };
        Db.ShiftAssignments.Add(assignment);
        await Db.SaveChangesAsync(Ct);
        return assignment;
    }

    private ShiftChangeRequest NewRequest(ShiftAssignment assignment) =>
        new(assignment, Start.UtcDateTime, Start.AddHours(8).UtcDateTime, "Yêu cầu kiểm thử", _clock.Now.UtcDateTime);

    private async Task<ShiftChangeRequest> SeedRequestAsync(ShiftAssignment assignment, ShiftChangeRequestStatus status)
    {
        var item = NewRequest(assignment);
        Db.ShiftChangeRequests.Add(item);
        Db.Entry(item).Property(request => request.Status).CurrentValue = status;
        await Db.SaveChangesAsync(Ct);
        Db.Entry(item).State = EntityState.Detached;
        return item;
    }

    private static CreateShiftChangeRequest Request(Guid? id, string? reason = "Việc cá nhân") =>
        new() { ShiftAssignmentId = id, Reason = reason };

    private static User NewEmployee() => new()
    {
        Id = Guid.NewGuid(), FullName = "Nhân viên kiểm thử", Email = $"{Guid.NewGuid():N}@example.test",
        Role = UserRole.Employee, Status = UserStatus.Active, PasswordHash = "TestOnly", CreatedAt = Start.UtcDateTime
    };

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start.AddHours(-1);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ReadProbe : DbCommandInterceptor
    {
        public Action? BeforeRequestRead { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (BeforeRequestRead is { } action && command.CommandText.Contains("FROM \"ShiftChangeRequests\"", StringComparison.Ordinal))
            {
                BeforeRequestRead = null;
                action();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
