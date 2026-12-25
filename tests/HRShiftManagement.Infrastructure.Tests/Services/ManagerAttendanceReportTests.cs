using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class ManagerAttendanceReportTests : IAsyncLifetime
{
    private static readonly DateOnly WorkDate =
        new(2027, 1, 15);

    private readonly TestDatabaseFixture _fixture = new();

    private readonly FakeClock _clock = new()
    {
        Now = Utc(1)
    };

    private ManagerAttendanceService Service =>
        new(_fixture.Context, _clock);

    public Task InitializeAsync() =>
        _fixture.InitializeAsync();

    public Task DisposeAsync() =>
        _fixture.DisposeAsync().AsTask();

    // TEST 1: CA CHUA BAT DAU
    [Fact]
    public async Task BeforeShift_StartStatusIsNotStarted()
    {
        var employee = await AddEmployeeAsync("Nhan vien A");

        await AddAssignmentAsync(employee);

        _clock.Now = Utc(1); // 08:00 Viet Nam

        var result = await Service.GetReportAsync(
            null, WorkDate, WorkDate, 1, 20, default);

        Assert.Equal(
            "NotStarted",
            Assert.Single(result.Items).Status);
    }

    // TEST 2: HET CA NHUNG CHUA CHECK-IN
    [Fact]
    public async Task MissingCheckIn_AfterShiftEnd()
    {
        var employee = await AddEmployeeAsync("Nhan vien A");

        await AddAssignmentAsync(employee);

        _clock.Now = Utc(11); // 18:00 Viet Nam

        var result = await Service.GetReportAsync(
            null, WorkDate, WorkDate, 1, 20, default);

        var row = Assert.Single(result.Items);

        Assert.Equal("MissingCheckInOut", row.Status);
        Assert.Null(row.CheckedInAtUtc);
    }

    // TEST 3: CHUA CHECK-OUT SAU KHI HET CA
    [Fact]
    public async Task MissingCheckOut_AfterShiftEnd()
    {
        var employee = await AddEmployeeAsync("Nhan vien A");

        var assignment = await AddAssignmentAsync(employee);

        _fixture.Context.Attendances.Add(
            new Attendance(
                assignment,
                Utc(2).UtcDateTime,
                Utc(10).UtcDateTime,
                Utc(3).UtcDateTime));

        await _fixture.Context.SaveChangesAsync();

        _clock.Now = Utc(11);

        var result = await Service.GetReportAsync(
            employee.Id,
            WorkDate,
            WorkDate,
            1,
            20,
            default);

        Assert.Equal(
            "MissingCheckInOut",
            Assert.Single(result.Items).Status);
    }

    // TEST 4: LOC THEO NHAN VIEN
    [Fact]
    public async Task FilterEmployee_ReturnsOnlySelectedEmployee()
    {
        var employeeA = await AddEmployeeAsync("Nhan vien A");
        var employeeB = await AddEmployeeAsync("Nhan vien B");

        await AddAssignmentAsync(employeeA);
        await AddAssignmentAsync(employeeB);

        var result = await Service.GetReportAsync(
            employeeA.Id,
            WorkDate,
            WorkDate,
            1,
            20,
            default);

        Assert.Equal(1, result.TotalCount);

        Assert.Equal(
            employeeA.Id,
            Assert.Single(result.Items).EmployeeId);
    }

    // TEST 5: PHAN TRANG
    [Fact]
    public async Task Pagination_ReturnsCorrectPage()
    {
        var employeeA = await AddEmployeeAsync("Nhan vien A");
        var employeeB = await AddEmployeeAsync("Nhan vien B");

        await AddAssignmentAsync(employeeA);
        await AddAssignmentAsync(employeeB);

        var page1 = await Service.GetReportAsync(
            null, WorkDate, WorkDate, 1, 1, default);

        var page2 = await Service.GetReportAsync(
            null, WorkDate, WorkDate, 2, 1, default);

        Assert.Equal(2, page1.TotalCount);
        Assert.Single(page1.Items);
        Assert.Single(page2.Items);
        Assert.True(page1.HasMore);
        Assert.False(page2.HasMore);
    }

    // TEST 6: NGAY BAT DAU SAU NGAY KET THUC
    [Fact]
    public async Task InvalidDateRange_ThrowsException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => Service.GetReportAsync(
                null,
                WorkDate.AddDays(1),
                WorkDate,
                1,
                20,
                default));
    }

    [Theory]
    [InlineData(-30, 0, false)]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, true)]
    public async Task EmployeeAndManagerUseTheSamePunctualityFromTheStoredSnapshot(int minutes, int ticks, bool late)
    {
        var employee = await AddEmployeeAsync("Nhân viên A");
        var assignment = await AddAssignmentAsync(employee);
        _clock.Now = Utc(2).AddMinutes(minutes).AddTicks(ticks);
        var record = await new AttendanceService(_fixture.Context, _clock)
            .CheckInAsync(employee.Id, assignment.Id, default);
        Assert.Equal(late, record.IsLate);

        assignment.Shift.StartTime = late ? new TimeOnly(10, 0) : new TimeOnly(7, 0);
        await _fixture.Context.SaveChangesAsync();

        var report = await Service.GetReportAsync(employee.Id, WorkDate, WorkDate, 1, 1, default, isLate: late);
        var row = Assert.Single(report.Items);
        Assert.Equal(record.CheckedInAtUtc, row.CheckedInAtUtc);
        Assert.Equal(Utc(2), row.ScheduledStartUtc);
        Assert.Equal(late, row.IsLate);
        Assert.Equal(1, report.TotalCount);
        Assert.Empty((await Service.GetReportAsync(employee.Id, WorkDate, WorkDate, 1, 1, default, isLate: !late)).Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PunctualityFilterRunsBeforePaginationAndExcludesMissingCheckIns(bool late)
    {
        var other = await AddEmployeeAsync("A");
        await AddAssignmentAsync(other);
        var employee = await AddEmployeeAsync("B");
        var assignment = await AddAssignmentAsync(employee);
        _clock.Now = Utc(2).AddTicks(late ? 1 : 0);
        await new AttendanceService(_fixture.Context, _clock).CheckInAsync(employee.Id, assignment.Id, default);

        var report = await Service.GetReportAsync(null, WorkDate, WorkDate, 1, 1, default, isLate: late);
        Assert.Equal(employee.Id, Assert.Single(report.Items).EmployeeId);
        Assert.Equal(1, report.TotalCount);
        Assert.False(report.HasMore);
    }

    // HELPER: TAO NHAN VIEN
    private async Task<User> AddEmployeeAsync(string name)
    {
        var employee = new User
        {
            Id = Guid.NewGuid(),
            FullName = name,
            Email = $"{Guid.NewGuid():N}@example.test",
            PasswordHash = "TestOnly",
            Role = UserRole.Employee,
            Status = UserStatus.Active
        };

        _fixture.Context.Users.Add(employee);
        await _fixture.Context.SaveChangesAsync();

        return employee;
    }

    // HELPER: TAO PHAN CONG CA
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
                Name = $"Ca sáng {Guid.NewGuid():N}",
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

    private static DateTimeOffset Utc(int hour) =>
        new(2027, 1, 15, hour, 0, 0, TimeSpan.Zero);

    private sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
