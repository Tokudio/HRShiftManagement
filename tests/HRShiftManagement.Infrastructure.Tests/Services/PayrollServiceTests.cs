using System.Globalization;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed partial class PayrollServiceTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Day = new(2026, 12, 14);

    [Fact]
    public async Task RateCarriesForwardAndRoundingUsesTotalMinutes()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(15.01m, 2026, 11);
        data.Rate(999m, 2027, 1);
        data.Attend(data.Shift(Day), Utc(Day, 1), 1);
        data.Attend(data.Shift(Day.AddDays(1)), Utc(Day.AddDays(1), 1), 1);

        var preview = await data.Preview();
        var row = Assert.Single(preview.Employees);
        Assert.Equal(11, row.EffectiveRate!.EffectiveMonth);
        Assert.Equal(2, row.TotalWorkingMinutes);
        Assert.Equal(1m, row.EstimatedGrossSalary);
        Assert.Equal(new decimal?[] { 0m, 1m }, row.AttendanceDetails.Select(d => d.EstimatedAmount));
        Assert.True(row.CanConfirm);
    }

    [Theory]
    [InlineData(11, 30)]
    [InlineData(12, 31)]
    public async Task OvernightBelongsToStartMonthEvenAfterAssignmentRemoval(int month, int day)
    {
        await using var data = await Seed.CreateAsync(UserStatus.Locked);
        data.Rate(25000m, 2026, month);
        var date = new DateOnly(2026, month, day);
        var shift = data.Shift(date, start: 22, end: 6);
        data.Attend(shift, Utc(date, 15), 480);
        await data.Db.SaveChangesAsync();
        data.Db.ShiftAssignments.Remove(shift);

        var preview = await data.Preview(2026, month);
        var employee = Assert.Single(preview.Employees);
        var detail = Assert.Single(employee.AttendanceDetails);
        Assert.Equal(date, detail.WorkDate);
        Assert.Equal(480, detail.ValidWorkingMinutes);
        Assert.Equal(200000m, detail.EstimatedAmount);
        Assert.Null(detail.ShiftId);
        Assert.Equal("LockedEmployee", Assert.Single(employee.Warnings).Code);
        Assert.True(employee.CanConfirm);
        var next = date.AddMonths(1);
        Assert.Equal(0L, (await data.Preview(next.Year, next.Month)).TotalValidWorkingMinutes);
    }

    [Theory]
    [InlineData(null, null, "MissingCheckOut")]
    [InlineData(120, null, "MissingWorkingMinutes")]
    [InlineData(120, -1, "InvalidAttendanceDuration")]
    [InlineData(120, 121, "InvalidAttendanceDuration")]
    [InlineData(-1, 0, "InvalidAttendanceDuration")]
    [InlineData(0, 0, null)]
    public async Task AttendanceAnomaliesDoNotProducePay(int? elapsed, int? minutes, string? expected)
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(25000m);
        // Chỉ fixture SQLite trong bộ nhớ mô phỏng dữ liệu cũ không còn hợp CHECK constraint.
        await data.Db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON");
        var attendance = data.Attend(data.Shift(Day), Utc(Day, 1), null);
        if (elapsed is { } value)
            data.Db.Entry(attendance).Property(a => a.CheckedOutAtUtc).CurrentValue = Utc(Day, 1).AddMinutes(value);
        data.Db.Entry(attendance).Property(a => a.ActualWorkingMinutes).CurrentValue = minutes;

        var row = Assert.Single((await data.Preview()).Employees);
        Assert.Equal(0m, row.EstimatedGrossSalary);
        if (expected is null)
        {
            Assert.Empty(row.Warnings);
            Assert.Equal(0m, Assert.Single(row.AttendanceDetails).EstimatedAmount);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(row.Warnings).Code);
            Assert.Null(Assert.Single(row.AttendanceDetails).EstimatedAmount);
            Assert.False(row.CanConfirm);
        }
    }

    [Fact]
    public async Task FutureRateDoesNotPriceCompletedAttendance()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(25000m, 2027, 1);
        data.Attend(data.Shift(Day), Utc(Day, 1), 60);
        var row = Assert.Single((await data.Preview()).Employees);
        Assert.Equal(60L, row.TotalWorkingMinutes);
        Assert.Null(row.EffectiveRate);
        Assert.Null(Assert.Single(row.AttendanceDetails).EstimatedAmount);
        Assert.Equal("MissingSalaryRate", Assert.Single(row.Warnings).Code);
    }

    [Theory]
    [InlineData("Full")]
    [InlineData("Partial")]
    [InlineData("Pending")]
    [InlineData("Rejected")]
    public async Task LeaveCoverageUsesApprovedIntervals(string kind)
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(25000m);
        data.Shift(Day);
        var leave = data.Leave(Utc(Day, 1), Utc(Day, kind == "Partial" ? 3 : 10), kind);
        var row = Assert.Single((await data.Preview()).Employees);
        Assert.Equal(0m, row.EstimatedGrossSalary);
        var detail = Assert.Single(row.AttendanceDetails);
        switch (kind)
        {
            case "Full":
                Assert.Equal(PayrollLeaveCoverage.Full, detail.LeaveCoverage);
                Assert.Empty(row.Warnings);
                Assert.Equal(leave.Id, Assert.Single(row.ApprovedLeaves).Id);
                break;
            case "Partial":
                Assert.Equal(PayrollLeaveCoverage.Partial, detail.LeaveCoverage);
                Assert.Contains(row.Warnings, w => w.Code == "PartialLeaveRequiresReview");
                Assert.Contains(row.Warnings, w => w.Code == "MissingCheckIn");
                break;
            default:
                Assert.Equal(PayrollLeaveCoverage.None, detail.LeaveCoverage);
                Assert.Equal("MissingCheckIn", Assert.Single(row.Warnings).Code);
                Assert.Empty(row.ApprovedLeaves);
                break;
        }
    }

    [Fact]
    public async Task PartialLeaveSeparatesWorkOutsideLeaveFromConflictingWork()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(25000m);
        data.Attend(data.Shift(Day), Utc(Day, 1), 60);
        data.Attend(data.Shift(Day.AddDays(1)), Utc(Day.AddDays(1), 1), 120);
        data.Leave(Utc(Day, 2), Utc(Day, 4), "Partial");
        data.Leave(Utc(Day.AddDays(1), 2), Utc(Day.AddDays(1), 4), "Partial");
        var row = Assert.Single((await data.Preview()).Employees);
        Assert.Equal(25000m, row.EstimatedGrossSalary);
        Assert.Equal(new[] { 60, 0 }, row.AttendanceDetails.Select(d => d.ValidWorkingMinutes));
        Assert.Contains(row.Warnings, w => w.Code == "AttendanceDuringApprovedLeave");
        Assert.False(row.CanConfirm);
    }

    [Fact]
    public async Task OverlapAcrossPeriodsBlocksBothAndKeepsRelatedIds()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(25000m);
        var last = new DateOnly(2026, 12, 31);
        var next = last.AddDays(1);
        var first = data.Attend(data.Shift(last, 22, 6), Utc(last, 15), 480);
        var second = data.Attend(data.Shift(next, 1, 9), Utc(last, 18), 60);
        var dec = await data.Preview();
        var jan = await data.Preview(2027, 1);
        Assert.Equal(0, dec.TotalValidWorkingMinutes);
        Assert.Equal(0, jan.TotalValidWorkingMinutes);
        foreach (var (result, source, other) in new[] { (dec, first, second), (jan, second, first) })
        {
            var warning = Assert.Single(Assert.Single(result.Employees).Warnings);
            Assert.Equal("OverlappingAttendance", warning.Code);
            Assert.Equal(source.Id, warning.RecordId);
            Assert.Equal(other.Id, Assert.Single(warning.RelatedRecordIds));
        }
    }

    [Fact]
    public async Task HashIgnoresClockAndCultureButTracksPayrollInputs()
    {
        await using var data = await Seed.CreateAsync();
        var rate = data.Rate(25000m);
        data.Attend(data.Shift(Day.AddDays(1)), Utc(Day.AddDays(1), 1), 60);
        var first = data.Attend(data.Shift(Day), Utc(Day, 1), 60);
        var leave = data.Leave(Utc(Day, 2), Utc(Day, 4), "Pending");
        var initial = await data.Preview();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            var repeated = await data.Preview(at: Now.AddMinutes(1));
            Assert.NotEqual(initial.GeneratedAtUtc, repeated.GeneratedAtUtc);
            Assert.Equal(initial.PreviewHash, repeated.PreviewHash);
            Assert.Equal(64, repeated.PreviewHash.Length);
            Assert.Equal(Day, Assert.Single(repeated.Employees).AttendanceDetails[0].WorkDate);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        data.Db.Entry(first).Property(a => a.ActualWorkingMinutes).CurrentValue = 59;
        var edited = await data.Preview();
        Assert.NotEqual(initial.PreviewHash, edited.PreviewHash);
        rate.UpdateRate(26000m, "fixture", Now);
        var repriced = await data.Preview();
        Assert.NotEqual(edited.PreviewHash, repriced.PreviewHash);
        leave.Approve(Guid.NewGuid(), Now);
        Assert.NotEqual(repriced.PreviewHash, (await data.Preview()).PreviewHash);
    }

    [Fact]
    public async Task MissingCheckInStartsAtScheduledEnd()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(25000m);
        data.Shift(Day);
        var end = Utc(Day, 10);
        var during = await data.Preview(at: end.AddTicks(-1));
        var after = await data.Preview(at: end);
        Assert.Contains("UnfinishedShiftInPeriod", during.BlockingCodes);
        Assert.DoesNotContain("MissingCheckIn", during.BlockingCodes);
        Assert.True(after.HasBlockingWarnings);
        Assert.NotEqual(during.PreviewHash, after.PreviewHash);
    }

    private static DateTime Utc(DateOnly date, int hour) => date.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc);

    private sealed class Seed(TestDatabaseFixture fixture, User employee) : IAsyncDisposable
    {
        public HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext Db => fixture.Context;

        public static async Task<Seed> CreateAsync(UserStatus status = UserStatus.Active,
            Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor = null)
        {
            var fixture = interceptor is null ? new TestDatabaseFixture() : new TestDatabaseFixture(interceptor);
            await fixture.InitializeAsync();
            var employee = new User
            {
                Id = Guid.NewGuid(), Email = "employee@example.test", FullName = "Nhân viên",
                Role = UserRole.Employee, Status = status, PasswordHash = "fixture"
            };
            fixture.Context.Users.Add(employee);
            fixture.Context.EmployeeProfiles.Add(new EmployeeProfile
            {
                Id = Guid.NewGuid(), UserId = employee.Id, EmployeeCode = "NV001", FullName = "Nhân viên"
            });
            return new(fixture, employee);
        }

        public EmployeeSalaryRate Rate(decimal value, int year = 2026, int month = 12)
        {
            var rate = new EmployeeSalaryRate(employee.Id, value, year, month, "fixture", Now);
            Db.EmployeeSalaryRates.Add(rate);
            return rate;
        }

        public ShiftAssignment Shift(DateOnly date, int start = 8, int end = 17)
        {
            var shift = new Shift
            {
                Id = Guid.NewGuid(), Name = Guid.NewGuid().ToString(), StartTime = new(start, 0),
                EndTime = new(end, 0), MinEmployees = 1, MaxEmployees = 2
            };
            var assignment = new ShiftAssignment
            {
                Id = Guid.NewGuid(), Shift = shift, EmployeeId = employee.Id, WorkDate = date
            };
            Db.ShiftAssignments.Add(assignment);
            return assignment;
        }

        public Attendance Attend(ShiftAssignment assignment, DateTime checkIn, int? minutes)
        {
            var start = Utc(assignment.WorkDate, 0).Add(assignment.Shift.StartTime.ToTimeSpan()).AddHours(-7);
            var end = Utc(assignment.WorkDate, 0).Add(assignment.Shift.EndTime.ToTimeSpan()).AddHours(-7);
            if (end < start)
                end = end.AddDays(1);
            var record = new Attendance(assignment, start, end, checkIn);
            Db.Attendances.Add(record);
            if (minutes is { } duration)
            {
                Db.Entry(record).Property(a => a.CheckedOutAtUtc).CurrentValue = checkIn.AddMinutes(duration);
                Db.Entry(record).Property(a => a.ActualWorkingMinutes).CurrentValue = duration;
            }
            return record;
        }

        public LeaveRequest Leave(DateTime start, DateTime end, string kind)
        {
            var leave = new LeaveRequest(employee.Id, start, end, "fixture", Now);
            if (kind is "Full" or "Partial")
                leave.Approve(Guid.NewGuid(), Now);
            else if (kind == "Rejected")
                leave.Reject(Guid.NewGuid(), "fixture", Now);
            Db.LeaveRequests.Add(leave);
            return leave;
        }

        public async Task<PayrollPreviewResponse> Preview(int year = 2026, int month = 12, DateTime? at = null)
        {
            await Db.SaveChangesAsync();
            return await new PayrollService(Db, new Clock(at ?? Now)).PreviewPayrollAsync(year, month, default);
        }

        public ValueTask DisposeAsync() => fixture.DisposeAsync();
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
