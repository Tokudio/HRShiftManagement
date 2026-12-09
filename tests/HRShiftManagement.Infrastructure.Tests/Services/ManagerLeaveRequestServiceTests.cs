using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class ManagerLeaveRequestServiceTests : IAsyncLifetime
{
    private static readonly DateOnly WorkDate =
        new(2027, 1, 15);

    private readonly TestDatabaseFixture _fixture = new();

    private readonly FakeClock _clock = new()
    {
        Now = Utc(6)
    };

    private readonly FakeLeaveRequestLock _lock = new();

    private readonly User _manager = NewUser(UserRole.Manager);
    private readonly User _employee = NewUser(UserRole.Employee);
    private readonly User _otherEmployee = NewUser(UserRole.Employee);

    private ManagerLeaveRequestService Service =>
        new(_fixture.Context, _clock, _lock);

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();

        _fixture.Context.Users.AddRange(
            _manager,
            _employee,
            _otherEmployee);

        await _fixture.Context.SaveChangesAsync();
    }

    public Task DisposeAsync() =>
        _fixture.DisposeAsync().AsTask();

    // TEST 1: DUYET DON KHONG XOA DON
    [Fact]
    public async Task Approve_ChangesStatusWithoutDeletingRequest()
    {
        var request = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        var result = await Service.ApproveAsync(
            request.Id, _manager.Id, default);

        var saved = await _fixture.Context.LeaveRequests
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal("Approved", result.Request.Status);
        Assert.Equal(LeaveRequestStatus.Approved, saved.Status);
        Assert.Equal(request.Id, saved.Id);
        Assert.Equal(_manager.Id, saved.ReviewedByUserId);
        Assert.NotNull(saved.ReviewedAtUtc);

        Assert.Equal(
            1,
            await _fixture.Context.LeaveRequests.CountAsync());
    }

    // TEST 2: CHI GO CA TRUNG GIO NGHI
    [Fact]
    public async Task Approve_RemovesOnlyOverlappingAssignments()
    {
        var request = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        var overlapping = await AddAssignmentAsync(
            _employee, 9, 17);

        var nonOverlapping = await AddAssignmentAsync(
            _employee, 17, 20);

        var other = await AddAssignmentAsync(
            _otherEmployee, 9, 17);

        var result = await Service.ApproveAsync(
            request.Id, _manager.Id, default);

        var ids = await _fixture.Context.ShiftAssignments
            .AsNoTracking()
            .Select(a => a.Id)
            .ToListAsync();

        Assert.Equal(1, result.RemovedShiftAssignments);
        Assert.DoesNotContain(overlapping.Id, ids);
        Assert.Contains(nonOverlapping.Id, ids);
        Assert.Contains(other.Id, ids);

        Assert.True(
            await _fixture.Context.LeaveRequests
                .AnyAsync(r => r.Id == request.Id));
    }

    // TEST 3: CA QUA DEM
    [Fact]
    public async Task Approve_RemovesOverlappingOvernightShift()
    {
        var nightShift = await AddAssignmentAsync(
            _employee, 22, 6);

        var request = await AddLeaveAsync(
            _employee,
            Utc(22),
            Utc(22).AddMinutes(30));

        var result = await Service.ApproveAsync(
            request.Id, _manager.Id, default);

        Assert.Equal(1, result.RemovedShiftAssignments);

        Assert.False(
            await _fixture.Context.ShiftAssignments
                .AnyAsync(a => a.Id == nightShift.Id));
    }

    // TEST 4: TU CHOI CO LY DO
    [Fact]
    public async Task Reject_SavesReasonAndKeepsAssignment()
    {
        var request = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        var assignment = await AddAssignmentAsync(
            _employee, 9, 17);

        var result = await Service.RejectAsync(
            request.Id,
            _manager.Id,
            "  Thieu nhan su  ",
            default);

        var saved = await _fixture.Context.LeaveRequests
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal("Rejected", result.Request.Status);
        Assert.Equal(LeaveRequestStatus.Rejected, saved.Status);
        Assert.Equal("Thieu nhan su", saved.RejectionReason);
        Assert.Equal(0, result.RemovedShiftAssignments);

        Assert.True(
            await _fixture.Context.ShiftAssignments
                .AnyAsync(a => a.Id == assignment.Id));
    }

    // TEST 5, 6: TU CHOI KHONG NHAP LY DO
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Reject_EmptyReasonThrowsException(
        string reason)
    {
        var request = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        await Assert.ThrowsAsync<ArgumentException>(
            () => Service.RejectAsync(
                request.Id,
                _manager.Id,
                reason,
                default));

        var saved = await _fixture.Context.LeaveRequests
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal(LeaveRequestStatus.Pending, saved.Status);
    }

    // TEST 7: KHONG CHO DUYET LAN HAI
    [Fact]
    public async Task Approve_AlreadyApprovedThrowsException()
    {
        var request = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        await Service.ApproveAsync(
            request.Id, _manager.Id, default);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Service.ApproveAsync(
                request.Id, _manager.Id, default));

        Assert.Equal(
            1,
            await _fixture.Context.LeaveRequests.CountAsync());
    }

    // TEST 8: NHAN VIEN KHONG DUOC DUYET DON
    [Fact]
    public async Task Approve_NonManagerIsForbidden()
    {
        var request = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service.ApproveAsync(
                request.Id,
                _otherEmployee.Id,
                default));

        var saved = await _fixture.Context.LeaveRequests
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal(LeaveRequestStatus.Pending, saved.Status);
    }

    // TEST 9: CHUA DUYET TREN, DA DUYET DUOI
    [Fact]
    public async Task GetAll_SortsPendingBeforeApprovedAndRejected()
    {
        var approved = await AddLeaveAsync(
            _employee, Utc(4), Utc(5), "Da duyet");

        await Service.ApproveAsync(
            approved.Id, _manager.Id, default);

        var rejected = await AddLeaveAsync(
            _employee, Utc(6), Utc(7), "Da tu choi");

        await Service.RejectAsync(
            rejected.Id,
            _manager.Id,
            "Khong hop le",
            default);

        var pending = await AddLeaveAsync(
            _otherEmployee, Utc(8), Utc(9), "Cho duyet");

        var result = await Service.GetAllAsync(
            1, 20, default);

        Assert.Equal(3, result.TotalCount);

        Assert.Equal(
            new[] { pending.Id, approved.Id, rejected.Id },
            result.Items.Select(x => x.Id).ToArray());

        Assert.Equal(
            new[] { "Pending", "Approved", "Rejected" },
            result.Items.Select(x => x.Status).ToArray());
    }

    // TEST 10: LOC CHI DON PENDING
    [Fact]
    public async Task GetPending_ReturnsOnlyPendingRequests()
    {
        var approved = await AddLeaveAsync(
            _employee, Utc(4), Utc(5));

        var pending = await AddLeaveAsync(
            _otherEmployee, Utc(6), Utc(7));

        await Service.ApproveAsync(
            approved.Id, _manager.Id, default);

        var result = await Service.GetPendingAsync(
            1, 20, default);

        Assert.Equal(1, result.TotalCount);

        Assert.Equal(
            pending.Id,
            Assert.Single(result.Items).Id);
    }

    // HELPER: TAO DON NGHI PHEP
    private async Task<LeaveRequest> AddLeaveAsync(
        User employee,
        DateTimeOffset start,
        DateTimeOffset end,
        string reason = "Nghi phep")
    {
        var leave = new LeaveRequest(
            employee.Id,
            start.UtcDateTime,
            end.UtcDateTime,
            reason,
            Utc(0).UtcDateTime);

        _fixture.Context.LeaveRequests.Add(leave);
        await _fixture.Context.SaveChangesAsync();

        return leave;
    }

    // HELPER: TAO CA LAM VIEC
    private async Task<ShiftAssignment> AddAssignmentAsync(
        User employee,
        int startHour,
        int endHour)
    {
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            WorkDate = WorkDate,

            Shift = new Shift
            {
                Id = Guid.NewGuid(),
                Name = $"Ca {startHour} - {endHour} {Guid.NewGuid():N}",
                StartTime = new TimeOnly(startHour, 0),
                EndTime = new TimeOnly(endHour, 0),
                MinEmployees = 1,
                MaxEmployees = 5
            }
        };

        _fixture.Context.ShiftAssignments.Add(assignment);
        await _fixture.Context.SaveChangesAsync();

        return assignment;
    }

    // HELPER: TAO NGUOI DUNG
    private static User NewUser(UserRole role) => new()
    {
        Id = Guid.NewGuid(),
        FullName = $"Nguoi dung {role}",
        Email = $"{Guid.NewGuid():N}@example.test",
        PasswordHash = "TestOnly",
        Role = role,
        Status = UserStatus.Active
    };

    private static DateTimeOffset Utc(int hour) =>
        new(2027, 1, 15, hour, 0, 0, TimeSpan.Zero);

    private sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeLeaveRequestLock : ILeaveRequestLock
    {
        public Task AcquireAsync(
            Guid userId,
            CancellationToken ct) =>
            Task.CompletedTask;
    }
}
