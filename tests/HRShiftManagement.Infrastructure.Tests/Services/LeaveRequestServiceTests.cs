using System.Globalization;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.LeaveRequests;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class LeaveRequestServiceTests : IAsyncLifetime
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateTimeOffset Now = new(2027, 1, 15, 2, 0, 0, TimeSpan.Zero);
    private readonly TestDatabaseFixture _fixture = new();
    private readonly TestClock _clock = new();
    private readonly TestLock _lock = new();
    private readonly User _employee = NewEmployee();
    private readonly User _otherEmployee = NewEmployee();
    private ApplicationDbContext Db => _fixture.Context;
    private LeaveRequestService Service => new(Db, _clock, _lock);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        Db.Users.AddRange(_employee, _otherEmployee);
        await Db.SaveChangesAsync(Ct);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync().AsTask();

    [Fact]
    public async Task CreateStoresUtcValuesTrimmedReasonPendingAndAuditFields()
    {
        _lock.OnAcquire = (userId, _) =>
        {
            Assert.NotNull(Db.Database.CurrentTransaction);
            Assert.Equal(_employee.Id, userId);
            return Task.CompletedTask;
        };
        var request = new CreateLeaveRequest
        {
            StartTime = "2027-01-15T09:00:00+07:00",
            EndTime = "2027-01-15T11:30:45.1234567+07:00",
            Reason = "  Việc gia đình  "
        };

        var result = await Service.CreateAsync(_employee.Id, request, Ct);
        var saved = await Db.LeaveRequests.AsNoTracking().SingleAsync(Ct);

        Assert.Equal(saved.Id, result.Id);
        Assert.Equal(Now.UtcDateTime, result.StartTimeUtc);
        Assert.Equal(Now.AddHours(2.5).AddSeconds(45).AddTicks(1_234_567).UtcDateTime, result.EndTimeUtc);
        Assert.Equal(DateTimeKind.Utc, result.StartTimeUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, result.EndTimeUtc.Kind);
        Assert.Equal("Pending", result.Status);
        Assert.Equal("Việc gia đình", result.Reason);
        Assert.Equal(Now.UtcDateTime, result.CreatedAt);
        Assert.Null(result.UpdatedAt);
        Assert.Equal(_employee.Id, saved.UserId);
        Assert.Equal(LeaveRequestStatus.Pending, saved.Status);
        Assert.Equal(result.StartTimeUtc, saved.StartTimeUtc);
        Assert.Equal(result.EndTimeUtc, saved.EndTimeUtc);
        Assert.Equal(result.Reason, saved.Reason);
        Assert.Equal(Now.UtcDateTime, saved.CreatedAt);
        Assert.Equal(_employee.Id.ToString(), saved.CreatedBy);
        Assert.Null(Db.Database.CurrentTransaction);
        Assert.Empty(Db.ChangeTracker.Entries<LeaveRequest>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n\u00a0 ")]
    public async Task ReasonIsRequiredAfterTrimming(string? reason)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(1, 2, reason), Ct));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task ReasonLengthIsMeasuredAfterTrimming()
    {
        var limit = new string('x', LeaveRequest.ReasonMaxLength);
        var result = await Service.CreateAsync(_employee.Id, Request(1, 2, $"  {limit}  "), Ct);
        Assert.Equal(limit, result.Reason);

        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(2, 3, limit + "x"), Ct));
        Assert.Equal(1, await Db.LeaveRequests.CountAsync(Ct));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task EndMustBeStrictlyAfterStart(int end)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(1, end), Ct));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task StartInPastIsRejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(-1, 1), Ct));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
    }

    [Fact]
    public async Task CurrentTimeIsCheckedAgainAfterWaitingForLock()
    {
        _lock.OnAcquire = (_, _) =>
        {
            _clock.Now = Now.AddHours(1).AddTicks(1);
            return Task.CompletedTask;
        };

        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(_employee.Id, Request(1, 2), Ct));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
        Assert.Null(Db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task CreateRechecksAccountStatusWithinTransaction()
    {
        _employee.Status = UserStatus.Locked;
        await Db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service.CreateAsync(_employee.Id, Request(1, 2), Ct));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
    }

    [Theory]
    [InlineData(2.0, 4.0)]
    [InlineData(2.5, 3.5)]
    [InlineData(1.0, 5.0)]
    [InlineData(1.0, 3.0)]
    [InlineData(3.0, 5.0)]
    public async Task PendingRequestBlocksAllOverlappingIntervals(double start, double end)
    {
        await SeedAsync(_employee, LeaveRequestStatus.Pending);
        await Assert.ThrowsAsync<LeaveRequestOverlapException>(
            () => Service.CreateAsync(_employee.Id, Request(start, end), Ct));
        Assert.Equal(1, await Db.LeaveRequests.CountAsync(Ct));
    }

    [Theory]
    [InlineData(1.0, 2.0)]
    [InlineData(4.0, 5.0)]
    [InlineData(5.0, 6.0)]
    public async Task AdjacentAndDisjointIntervalsAreAllowed(double start, double end)
    {
        await SeedAsync(_employee, LeaveRequestStatus.Pending);
        var result = await Service.CreateAsync(_employee.Id, Request(start, end), Ct);
        Assert.Equal("Pending", result.Status);
        Assert.Equal(2, await Db.LeaveRequests.CountAsync(Ct));
    }

    [Fact]
    public async Task ApprovedRequestBlocksAnOverlappingInterval()
    {
        await SeedAsync(_employee, LeaveRequestStatus.Approved);
        await Assert.ThrowsAsync<LeaveRequestOverlapException>(() => Service.CreateAsync(_employee.Id, Request(2, 4), Ct));
        Assert.Equal(1, await Db.LeaveRequests.CountAsync(Ct));
    }

    [Fact]
    public async Task RejectedRequestDoesNotBlockAnOverlappingInterval()
    {
        await SeedAsync(_employee, LeaveRequestStatus.Rejected);
        await Service.CreateAsync(_employee.Id, Request(2, 4), Ct);
        Assert.Equal(2, await Db.LeaveRequests.CountAsync(Ct));
    }

    [Fact]
    public async Task OtherEmployeesCanRequestTheSameInterval()
    {
        await SeedAsync(_otherEmployee, LeaveRequestStatus.Approved);
        var result = await Service.CreateAsync(_employee.Id, Request(2, 4), Ct);
        Assert.Equal(_employee.Id, (await Db.LeaveRequests.AsNoTracking().SingleAsync(item => item.Id == result.Id, Ct)).UserId);
    }

    [Fact]
    public async Task AnOpenAttendanceDoesNotBlockCreationOrChangeSchedulingData()
    {
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(), EmployeeId = _employee.Id, WorkDate = DateOnly.FromDateTime(Now.UtcDateTime),
            Shift = new Shift
            {
                Id = Guid.NewGuid(), Name = "Ca kiểm thử", StartTime = new TimeOnly(9, 0),
                EndTime = new TimeOnly(17, 0), MinEmployees = 1, MaxEmployees = 5
            }
        };
        Db.ShiftAssignments.Add(assignment);
        var attendance = new Attendance(assignment, Now.UtcDateTime, Now.AddHours(8).UtcDateTime, Now.UtcDateTime);
        Db.Attendances.Add(attendance);
        await Db.SaveChangesAsync(Ct);

        await Service.CreateAsync(_employee.Id, Request(1, 2), Ct);

        var savedAssignment = await Db.ShiftAssignments.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(assignment.Id, savedAssignment.Id);
        Assert.Equal(assignment.EmployeeId, savedAssignment.EmployeeId);
        Assert.Equal(assignment.ShiftId, savedAssignment.ShiftId);
        Assert.Equal(assignment.WorkDate, savedAssignment.WorkDate);
        Assert.Null(savedAssignment.UpdatedAt);
        var savedAttendance = await Db.Attendances.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(attendance.Id, savedAttendance.Id);
        Assert.Equal(assignment.Id, savedAttendance.ShiftAssignmentId);
        Assert.Equal(attendance.CheckedInAtUtc, savedAttendance.CheckedInAtUtc);
        Assert.Null(savedAttendance.CheckedOutAtUtc);
        Assert.Null(savedAttendance.ActualWorkingMinutes);
        Assert.Null(savedAttendance.UpdatedAt);
        Assert.False(await Db.Notifications.AnyAsync(Ct));
    }

    [Fact]
    public async Task FailedInsertLeavesNoPartialRecordAndClearsTracking()
    {
        await Db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectLeaveRequest AFTER INSERT ON LeaveRequests
            BEGIN
                SELECT RAISE(ABORT, 'Test leave insert failure');
            END
            """, Ct);

        await Assert.ThrowsAsync<DbUpdateException>(() => Service.CreateAsync(_employee.Id, Request(1, 2), Ct));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
        Assert.Empty(Db.ChangeTracker.Entries<LeaveRequest>());
        Assert.Null(Db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task CancellationWhileAcquiringLockRollsBack()
    {
        using var cancellation = new CancellationTokenSource();
        _lock.OnAcquire = (_, token) =>
        {
            Assert.Equal(cancellation.Token, token);
            cancellation.Cancel();
            return Task.FromCanceled(token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service.CreateAsync(_employee.Id, Request(1, 2), cancellation.Token));
        Assert.False(await Db.LeaveRequests.AnyAsync(Ct));
        Assert.Null(Db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task ProductionLockDoesNotSilentlySkipUnsupportedProvider()
    {
        var sqlServerLock = new SqlServerLeaveRequestLock(Db);
        await Assert.ThrowsAsync<NotSupportedException>(() => sqlServerLock.AcquireAsync(_employee.Id, Ct));
    }

    [Fact]
    public async Task HistoryReturnsOnlyOwnRequestsInStableOrderWithAllStatuses()
    {
        await SeedAsync(_otherEmployee, LeaveRequestStatus.Approved, Now.AddMinutes(2));
        var first = await SeedAsync(_employee, LeaveRequestStatus.Pending);
        var second = await SeedAsync(_employee, LeaveRequestStatus.Approved);
        var latest = await SeedAsync(_employee, LeaveRequestStatus.Rejected, Now.AddMinutes(1));
        var tied = new[] { first, second }.OrderByDescending(item => item.Id).ToArray();

        var page1 = await Service.GetMyRequestsAsync(_employee.Id, 1, 2, Ct);
        Assert.True(page1.HasMore);
        Assert.Equal(new[] { latest.Id, tied[0].Id }, page1.Items.Select(item => item.Id));
        Assert.Equal(new[] { "Rejected", tied[0].Status.ToString() }, page1.Items.Select(item => item.Status));
        Assert.All(page1.Items, item => Assert.Equal(DateTimeKind.Utc, item.CreatedAt.Kind));

        var page2 = await Service.GetMyRequestsAsync(_employee.Id, 2, 2, Ct);
        Assert.False(page2.HasMore);
        Assert.Equal(2, page2.Page);
        var remaining = Assert.Single(page2.Items);
        Assert.Equal(tied[1].Id, remaining.Id);
        Assert.Equal(tied[1].Status.ToString(), remaining.Status);
    }

    [Fact]
    public async Task HistoryCanBeEmpty()
    {
        await SeedAsync(_otherEmployee, LeaveRequestStatus.Pending);
        var result = await Service.GetMyRequestsAsync(_employee.Id, 1, 20, Ct);
        Assert.Empty(result.Items);
        Assert.Equal(1, result.Page);
        Assert.False(result.HasMore);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1_000_001, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task HistoryRejectsInvalidPagination(int page, int pageSize)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service.GetMyRequestsAsync(_employee.Id, page, pageSize, Ct));
    }

    private async Task<LeaveRequest> SeedAsync(User owner, LeaveRequestStatus status, DateTimeOffset? created = null)
    {
        var item = new LeaveRequest(owner.Id, Now.AddHours(2).UtcDateTime, Now.AddHours(4).UtcDateTime,
            "Yêu cầu kiểm thử", (created ?? Now).UtcDateTime);
        Db.LeaveRequests.Add(item);
        Db.Entry(item).Property(request => request.Status).CurrentValue = status;
        await Db.SaveChangesAsync(Ct);
        Db.Entry(item).State = EntityState.Detached;
        return item;
    }

    private static CreateLeaveRequest Request(double start, double end, string? reason = "Việc cá nhân") => new()
    {
        StartTime = Now.AddHours(start).UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        EndTime = Now.AddHours(end).UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        Reason = reason
    };

    private static User NewEmployee() => new()
    {
        Id = Guid.NewGuid(), FullName = "Nhân viên kiểm thử", Email = $"{Guid.NewGuid():N}@example.test",
        PasswordHash = "TestOnly", Role = UserRole.Employee, Status = UserStatus.Active
    };

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = LeaveRequestServiceTests.Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TestLock : ILeaveRequestLock
    {
        public Func<Guid, CancellationToken, Task> OnAcquire { get; set; } = (_, _) => Task.CompletedTask;
        public Task AcquireAsync(Guid userId, CancellationToken ct) => OnAcquire(userId, ct);
    }
}
