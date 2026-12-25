using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed partial class PayrollServiceTests
{
    [Fact]
    public async Task ConfirmPersistsSnapshotsAndProtectsUsedRates()
    {
        await using var data = await Seed.CreateAsync(UserStatus.Locked);
        var rate = data.Rate(25000m, 2026, 10);
        // 61 phút -> làm tròn bậc 0.5h = 1.0h -> 25,000đ
        var attendance = data.Attend(data.Shift(Day), Utc(Day, 1), 61);
        var manager = AddManager(data);
        var preview = await data.Preview();
        var service = new PayrollService(data.Db, new Clock(Now));
        var confirmed = await service.ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default);
        Assert.Equal(25000m, confirmed.TotalAmount);
        Assert.Equal(61L, confirmed.TotalWorkingMinutes);
        Assert.Equal(DecStart, confirmed.FromDate);
        Assert.Equal(DecEnd, confirmed.ToDate);
        Assert.Equal(manager, confirmed.ConfirmedByUserId);
        Assert.Equal(Now, confirmed.ConfirmedAtUtc.UtcDateTime);
        Assert.Equal(confirmed.PayrollId, (await service.GetHistoryAsync(1, 20, DecStart, DecEnd, default)).Items.Single().PayrollId);

        var salary = new SalaryRateService(data.Db, new Clock(Now));
        var used = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            salary.UpdateAsync(rate.Id, new() { HourlyRate = 26000m }, manager, default));
        Assert.Equal("SalaryRateAlreadyUsed", used.Code);
        var retro = await Assert.ThrowsAsync<PayrollRuleException>(() => salary.CreateAsync(
            new() { UserId = attendance.UserId, EffectiveYear = 2026, EffectiveMonth = 11, HourlyRate = 27000m }, manager, default));
        Assert.Equal("SalaryRateAlreadyUsed", retro.Code);
        await salary.CreateAsync(new() { UserId = attendance.UserId, EffectiveYear = 2026, EffectiveMonth = 9, HourlyRate = 27000m }, manager, default);
        await salary.CreateAsync(new() { UserId = attendance.UserId, EffectiveYear = 2027, EffectiveMonth = 1, HourlyRate = 30000m }, manager, default);

        var profile = await data.Db.EmployeeProfiles.SingleAsync();
        profile.FullName = "Tên mới";
        profile.EmployeeCode = "NV002";
        data.Db.Entry(attendance).Property(a => a.ActualWorkingMinutes).CurrentValue = 1;
        await data.Db.SaveChangesAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(data.Db.Database.GetDbConnection()).Options;
        await using var reopened = new ApplicationDbContext(options);
        var reader = new PayrollService(reopened, new Clock(Now));
        var item = Assert.Single((await reader.GetDetailAsync(confirmed.PayrollId, default))!.Items);
        Assert.Equal("NV001", item.EmployeeCodeSnapshot);
        Assert.Equal("Nhân viên", item.FullNameSnapshot);
        Assert.Equal(25000m, item.Rate!.HourlyRate);
        Assert.Equal(25000m, item.TotalSalary);
        Assert.Equal(61, Assert.Single(item.Evidence.AttendanceDetails).RecordedWorkingMinutes);
        Assert.Equal(1.0m, Assert.Single(item.Evidence.AttendanceDetails).RoundedHours);

        // Chốt lại cùng kỳ đã thanh toán hết ca -> các ca đã bị loại trừ, không cho tính trùng
        var duplicate = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            reader.ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollHasBlockingWarnings", duplicate.Code);
        Assert.Single(await reopened.Payrolls.ToListAsync());
        Assert.Single(await reopened.PayrollItems.ToListAsync());
        Assert.Single(await reopened.PayrollShiftEntries.ToListAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IdentityChangeRejectsStaleAndZeroWorkCanBeConfirmedWithoutRate(bool changeName)
    {
        await using var data = await Seed.CreateAsync();
        var manager = AddManager(data);
        // 1 ca vắng không phép (0h, 0đ) nên có thể chốt kỳ lương không cần mức lương giờ
        var shift = data.Shift(Day);
        var attendance = Attendance.CreateForAdjustment(
            shift, Utc(Day, 1), Utc(Day, 10), manager, Now);
        attendance.ApplyStatusAdjustment(AttendanceAdjustmentStatus.UnexcusedAbsence, false, "Vắng không phép", manager, Now);
        data.Db.Attendances.Add(attendance);

        var preview = await data.Preview();
        Assert.True(preview.CanConfirm);
        var profile = await data.Db.EmployeeProfiles.SingleAsync();
        if (changeName)
            profile.FullName = "Tên khác";
        else
            profile.EmployeeCode = "NV009";
        var refreshed = await data.Preview();
        Assert.NotEqual(preview.PreviewHash, refreshed.PreviewHash);
        var service = new PayrollService(data.Db, new Clock(Now));
        var stale = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollPreviewChanged", stale.Code);
        Assert.Empty(await data.Db.Payrolls.ToListAsync());
        Assert.Empty(await data.Db.PayrollItems.ToListAsync());
        var saved = await service.ConfirmAsync(new(DecStart, DecEnd, refreshed.PreviewHash), manager, default);
        var row = Assert.Single((await service.GetDetailAsync(saved.PayrollId, default))!.Items);
        Assert.Null(row.Rate);
        Assert.Equal(0m, row.TotalSalary);
    }

    [Theory]
    [InlineData("MissingCheckIn")]
    [InlineData("MissingCheckOut")]
    [InlineData("MissingWorkingMinutes")]
    [InlineData("MissingSalaryRate")]
    [InlineData("OverlappingAttendance")]
    [InlineData("PartialLeaveRequiresReview")]
    [InlineData("AttendanceDuringApprovedLeave")]
    [InlineData("MissingEmployeeCode")]
    [InlineData("AttendanceAssignmentMismatch")]
    [InlineData("UnfinishedShiftInPeriod")]
    [InlineData("PayrollEmptyPeriod")]
    [InlineData("PayrollNoUnpaidShifts")]
    public async Task ConfirmationRejectsBlockers(string scenario)
    {
        await using var data = await Seed.CreateAsync();
        var manager = AddManager(data);
        var now = Now;
        var expectedCode = scenario is "MissingCheckIn" or "MissingCheckOut" ? "MissingCheckInOut" : scenario;
        if (scenario != "MissingSalaryRate")
            data.Rate(25000m);
        if (scenario == "UnfinishedShiftInPeriod")
        {
            data.Shift(new DateOnly(2026, 12, 31), 22, 6);
            // 05:00 VN ngày 01/01/2027 (22:00 UTC ngày 31/12/2026): ngày 31/12 không phải hôm nay (01/01), ca qua đêm chưa kết thúc
            now = new DateTime(2026, 12, 31, 22, 0, 0, DateTimeKind.Utc);
        }
        else if (scenario is not ("MissingEmployeeCode" or "PayrollEmptyPeriod" or "PayrollNoUnpaidShifts"))
        {
            var shift = data.Shift(Day);
            if (scenario != "MissingCheckIn")
            {
                var entry = data.Attend(shift, Utc(Day, 1), scenario == "MissingCheckOut" ? null : 120);
                if (scenario == "MissingWorkingMinutes")
                {
                    await data.Db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON");
                    data.Db.Entry(entry).Property(a => a.ActualWorkingMinutes).CurrentValue = null;
                }
                if (scenario == "AttendanceAssignmentMismatch")
                    shift.WorkDate = Day.AddDays(1);
            }
            if (scenario == "OverlappingAttendance")
                data.Attend(data.Shift(Day, 9, 18), Utc(Day, 2), 60);
            if (scenario == "PartialLeaveRequiresReview")
                data.Leave(Utc(Day, 4), Utc(Day, 5), "Partial");
            if (scenario == "AttendanceDuringApprovedLeave")
                data.Leave(Utc(Day, 1), Utc(Day, 10), "Full");
        }
        await data.Db.SaveChangesAsync();
        if (scenario == "MissingEmployeeCode")
        {
            data.Attend(data.Shift(Day), Utc(Day, 1), 120);
            (await data.Db.EmployeeProfiles.SingleAsync()).EmployeeCode = " ";
        }
        if (scenario == "PayrollEmptyPeriod")
            (await data.Db.Users.SingleAsync(u => u.Role == UserRole.Employee)).Role = UserRole.Admin;

        var preview = await data.Preview(at: now);
        Assert.Contains(expectedCode, preview.BlockingCodes);
        var service = new PayrollService(data.Db, new Clock(now));
        var rejected = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollHasBlockingWarnings", rejected.Code);
        Assert.Equal(0, await data.Db.Payrolls.CountAsync());
        Assert.Equal(0, await data.Db.PayrollItems.CountAsync());
    }

    [Fact]
    public async Task CannotConfirmFuturePeriod()
    {
        await using var data = await Seed.CreateAsync();
        var manager = AddManager(data);
        await data.Db.SaveChangesAsync();
        var service = new PayrollService(data.Db, new Clock(Now));
        // Now = 2027-01-02 07:00 VN -> fromDate = 2027-01-03 là tương lai
        var error = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 31), new string('A', 64)), manager, default));
        Assert.Equal("PayrollFuturePeriod", error.Code);
        Assert.Empty(await data.Db.Payrolls.ToListAsync());
    }

    [Fact]
    public async Task FailureAfterInsertsRollsBackTheWholePayroll()
    {
        var fault = new RejectSavedPayroll();
        await using var data = await Seed.CreateAsync(interceptor: fault);
        data.Rate(25000m);
        data.Attend(data.Shift(Day), Utc(Day, 1), 120);
        var manager = AddManager(data);
        var preview = await data.Preview();
        fault.Enabled = true;
        var service = new PayrollService(data.Db, new Clock(Now));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default));
        Assert.Equal(0, await data.Db.Payrolls.CountAsync());
        Assert.Equal(0, await data.Db.PayrollItems.CountAsync());
        Assert.Equal(0, await data.Db.PayrollShiftEntries.CountAsync());
    }

    [Fact]
    public async Task AggregateBeyondSqlDecimalPrecisionIsBlockedBeforePersistence()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(1m);
        var manager = AddManager(data);
        var start = Utc(Day, 1);
        var longEnd = start.AddMinutes(int.MaxValue);
        for (var i = 0; i < 280; i++)
        {
            var userId = Guid.NewGuid();
            var name = $"Nhân viên {i}";
            data.Db.Users.Add(new User
            {
                Id = userId, FullName = name, Email = $"overflow{i}@example.test",
                Role = UserRole.Employee, Status = UserStatus.Active, PasswordHash = "fixture"
            });
            data.Db.EmployeeProfiles.Add(new EmployeeProfile
            {
                Id = Guid.NewGuid(), UserId = userId, EmployeeCode = $"OV{i:D3}", FullName = name
            });
            data.Db.EmployeeSalaryRates.Add(new EmployeeSalaryRate(userId, 100_000_000m, 2026, 12, "fixture", Now));
            var assignment = new ShiftAssignment
            {
                Id = Guid.NewGuid(), EmployeeId = userId, WorkDate = Day,
                Shift = new Shift
                {
                    Id = Guid.NewGuid(), Name = $"Ca {i}", StartTime = new(8, 0), EndTime = new(17, 0),
                    MinEmployees = 1, MaxEmployees = 1
                }
            };
            data.Db.ShiftAssignments.Add(assignment);
            var attendance = new Attendance(assignment, start, longEnd, start);
            data.Db.Attendances.Add(attendance);
            data.Db.Entry(attendance).Property(a => a.CheckedOutAtUtc).CurrentValue = longEnd;
            data.Db.Entry(attendance).Property(a => a.ActualWorkingMinutes).CurrentValue = int.MaxValue;
        }

        var clock = new DateTime(7000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var preview = await data.Preview(at: clock);
        Assert.True(preview.TotalEstimatedGrossSalary > Payroll.MaxAmount);
        Assert.Contains("PayrollAmountOverflow", preview.BlockingCodes);
        var service = new PayrollService(data.Db, new Clock(clock));
        var rejected = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollHasBlockingWarnings", rejected.Code);
        Assert.Empty(await data.Db.Payrolls.ToListAsync());
    }

    [Fact]
    public async Task ConcurrentConfirmationsFromIndependentSqliteConnectionsCreateOnePayroll()
    {
        var connectionString = $"Data Source=payroll-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Foreign Keys=True";
        await using var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connectionString).Options;
        await using var seed = new ApplicationDbContext(options);
        await seed.Database.EnsureCreatedAsync();
        var employeeId = Guid.NewGuid();
        var firstManager = Guid.NewGuid();
        var secondManager = Guid.NewGuid();
        seed.Users.AddRange(
            NewUser(employeeId, "employee", UserRole.Employee),
            NewUser(firstManager, "manager1", UserRole.Manager),
            NewUser(secondManager, "manager2", UserRole.Manager));
        seed.EmployeeProfiles.Add(new EmployeeProfile
        {
            Id = Guid.NewGuid(), UserId = employeeId, EmployeeCode = "NV001", FullName = "Nhân viên"
        });
        seed.EmployeeSalaryRates.Add(new EmployeeSalaryRate(employeeId, 25000m, 2026, 12, "fixture", Now));
        var shift = new Shift
        {
            Id = Guid.NewGuid(), Name = "Ca sáng", StartTime = new(8, 0), EndTime = new(17, 0),
            MinEmployees = 1, MaxEmployees = 2
        };
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(), Shift = shift, EmployeeId = employeeId, WorkDate = Day
        };
        seed.ShiftAssignments.Add(assignment);
        var startUtc = Utc(Day, 1);
        var attendance = new Attendance(assignment, startUtc, startUtc.AddHours(9), startUtc);
        seed.Attendances.Add(attendance);
        seed.Entry(attendance).Property(a => a.CheckedOutAtUtc).CurrentValue = startUtc.AddHours(8);
        seed.Entry(attendance).Property(a => a.ActualWorkingMinutes).CurrentValue = 480;
        await seed.SaveChangesAsync();

        var preview = await new PayrollService(seed, new Clock(Now)).PreviewPayrollAsync(DecStart, DecEnd, default);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> Confirm(Guid manager) => Task.Run(async () =>
        {
            await start.Task;
            await using var db = new ApplicationDbContext(options);
            try
            {
                await new PayrollService(db, new Clock(Now))
                    .ConfirmAsync(new(DecStart, DecEnd, preview.PreviewHash), manager, default);
                return "Confirmed";
            }
            catch (PayrollRuleException ex)
            {
                return ex.Code;
            }
        });

        var first = Confirm(firstManager);
        var second = Confirm(secondManager);
        start.SetResult();
        var outcomes = await Task.WhenAll(first, second);
        Assert.Single(outcomes, o => o == "Confirmed");
        Assert.Single(outcomes, o => o is "PayrollShiftAlreadyPaid" or "PayrollHasBlockingWarnings");
        Assert.Equal(1, await seed.Payrolls.CountAsync());
        Assert.Equal(1, await seed.PayrollItems.CountAsync());
        Assert.Equal(1, await seed.PayrollShiftEntries.CountAsync());

        static User NewUser(Guid id, string name, UserRole role) => new()
        {
            Id = id, Email = name + "@example.test", FullName = name, Role = role,
            Status = UserStatus.Active, PasswordHash = "fixture"
        };
    }

    private static Guid AddManager(Seed data)
    {
        var manager = new User
        {
            Id = Guid.NewGuid(), Email = "manager@example.test", FullName = "Quản lý",
            Role = UserRole.Manager, Status = UserStatus.Active, PasswordHash = "fixture"
        };
        data.Db.Users.Add(manager);
        return manager.Id;
    }

    private sealed class RejectSavedPayroll : SaveChangesInterceptor
    {
        internal bool Enabled { get; set; }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            Enabled ? throw new InvalidOperationException("Fixture lỗi sau khi ghi, trước commit.") : ValueTask.FromResult(result);
    }
}
