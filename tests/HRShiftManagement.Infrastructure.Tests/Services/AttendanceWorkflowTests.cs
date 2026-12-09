using HRShiftManagement.Application.Common;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class AttendanceWorkflowTests : IAsyncLifetime
{
    private static readonly DateOnly WorkDate =
        new(2027, 1, 15);

    private readonly TestDatabaseFixture _fixture = new();

    private readonly FakeClock _clock = new()
    {
        Now = Utc(2)
    };

    private readonly User _employee = NewEmployee();

    private readonly User _otherEmployee = NewEmployee();

    private AttendanceService Service =>
        new(_fixture.Context, _clock);

    // ==========================================
    // KHOI TAO DATABASE KIEM THU
    // ==========================================

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();

        _fixture.Context.Users.AddRange(
            _employee,
            _otherEmployee
        );

        await _fixture.Context.SaveChangesAsync();
    }

    public Task DisposeAsync() =>
        _fixture.DisposeAsync().AsTask();

    // ==========================================
    // TEST 1: CHECK-IN THANH CONG
    // ==========================================

    [Fact]
    public async Task CheckIn_ValidShift_ShouldSucceed()
    {
        var assignment = await AddAssignmentAsync(_employee);

        var result = await Service.CheckInAsync(
            _employee.Id,
            assignment.Id,
            CancellationToken.None
        );

        Assert.Equal("CheckedIn", result.Status);
        Assert.Equal(Utc(2), result.CheckedInAtUtc);

        var saved = await _fixture.Context.Attendances
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal(_employee.Id, saved.UserId);
        Assert.Null(saved.CheckedOutAtUtc);
    }

    // ==========================================
    // TEST 2: CHECK-IN QUA SOM
    // ==========================================

    [Fact]
    public async Task CheckIn_TooEarly_ShouldFail()
    {
        var assignment = await AddAssignmentAsync(_employee);

        // 08:00 gio Viet Nam, ca bat dau 09:00
        _clock.Now = Utc(1);

        await Assert.ThrowsAsync<AttendanceConflictException>(
            () => Service.CheckInAsync(
                _employee.Id,
                assignment.Id,
                CancellationToken.None
            )
        );

        Assert.Empty(
            await _fixture.Context.Attendances.ToListAsync()
        );
    }

    // ==========================================
    // TEST 3: KHONG CHO CHECK-IN HAI LAN
    // ==========================================

    [Fact]
    public async Task CheckIn_Twice_ShouldFail()
    {
        var assignment = await AddAssignmentAsync(_employee);

        await Service.CheckInAsync(
            _employee.Id,
            assignment.Id,
            CancellationToken.None
        );

        await Assert.ThrowsAsync<AttendanceConflictException>(
            () => Service.CheckInAsync(
                _employee.Id,
                assignment.Id,
                CancellationToken.None
            )
        );

        Assert.Equal(
            1,
            await _fixture.Context.Attendances.CountAsync()
        );
    }

    // ==========================================
    // TEST 4: KHONG CHECK-IN CA CUA NGUOI KHAC
    // ==========================================

    [Fact]
    public async Task CheckIn_OtherEmployeeShift_ShouldFail()
    {
        var assignment =
            await AddAssignmentAsync(_otherEmployee);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.CheckInAsync(
                _employee.Id,
                assignment.Id,
                CancellationToken.None
            )
        );

        Assert.Empty(
            await _fixture.Context.Attendances.ToListAsync()
        );
    }

    // ==========================================
    // TEST 5: CHECK-OUT THANH CONG
    // ==========================================

    [Fact]
    public async Task CheckOut_AfterCheckIn_ShouldSucceed()
    {
        var assignment = await AddAssignmentAsync(_employee);

        await Service.CheckInAsync(
            _employee.Id,
            assignment.Id,
            CancellationToken.None
        );

        // Check-out sau 120 phut
        _clock.Now = Utc(4);

        var result = await Service.CheckOutAsync(
            _employee.Id,
            assignment.Id,
            CancellationToken.None
        );

        Assert.Equal("CheckedOut", result.Status);
        Assert.Equal(120, result.ActualWorkingMinutes);

        var saved = await _fixture.Context.Attendances
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal(120, saved.ActualWorkingMinutes);
        Assert.NotNull(saved.CheckedOutAtUtc);
    }

    // ==========================================
    // TEST 6: CHECK-OUT KHI CHUA CHECK-IN
    // ==========================================

    [Fact]
    public async Task CheckOut_WithoutCheckIn_ShouldFail()
    {
        var assignment = await AddAssignmentAsync(_employee);

        await Assert.ThrowsAsync<AttendanceConflictException>(
            () => Service.CheckOutAsync(
                _employee.Id,
                assignment.Id,
                CancellationToken.None
            )
        );
    }

    // ==========================================
    // HELPER: TAO CA LAM VIEC
    // ==========================================

    private async Task<ShiftAssignment> AddAssignmentAsync(
        User employee)
    {
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            WorkDate = WorkDate,

            Shift = new Shift
            {
                Id = Guid.NewGuid(),
                Name = "Ca sang",
                StartTime = new TimeOnly(9, 0),
                EndTime = new TimeOnly(17, 0),
                MinEmployees = 1,
                MaxEmployees = 5
            }
        };

        _fixture.Context.ShiftAssignments.Add(assignment);

        await _fixture.Context.SaveChangesAsync();

        return assignment;
    }

    // ==========================================
    // HELPER: TAO NHAN VIEN
    // ==========================================

    private static User NewEmployee() => new()
    {
        Id = Guid.NewGuid(),
        FullName = "Nhan vien kiem thu",
        Email = $"{Guid.NewGuid():N}@example.test",
        PasswordHash = "TestOnly",
        Role = UserRole.Employee,
        Status = UserStatus.Active
    };

    // ==========================================
    // HELPER: THOI GIAN UTC
    // ==========================================

    private static DateTimeOffset Utc(int hour) =>
        new(2027, 1, 15, hour, 0, 0, TimeSpan.Zero);

    private sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
