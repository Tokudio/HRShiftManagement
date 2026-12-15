using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Persistence.Context;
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
        var attendance = data.Attend(data.Shift(Day), Utc(Day, 1), 61);
        var manager = AddManager(data);
        var preview = await data.Preview();
        var service = new PayrollService(data.Db, new Clock(Now));
        var confirmed = await service.ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default);
        Assert.Equal(25417m, confirmed.TotalAmount);
        Assert.Equal(61L, confirmed.TotalWorkingMinutes);
        Assert.Equal(manager, confirmed.ConfirmedByUserId);
        Assert.Equal(Now, confirmed.ConfirmedAtUtc.UtcDateTime);
        Assert.Equal(confirmed.PayrollId, (await service.GetHistoryAsync(1, 20, 2026, 12, default)).Items.Single().PayrollId);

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
        var options = new DbContextOptionsBuilder<HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext>()
            .UseSqlite(data.Db.Database.GetDbConnection()).Options;
        await using var reopened = new HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext(options);
        var reader = new PayrollService(reopened, new Clock(Now));
        var item = Assert.Single((await reader.GetDetailAsync(confirmed.PayrollId, default))!.Items);
        Assert.Equal("NV001", item.EmployeeCodeSnapshot);
        Assert.Equal("Nhân viên", item.FullNameSnapshot);
        Assert.Equal(25000m, item.Rate!.HourlyRate);
        Assert.Equal(25417m, item.TotalSalary);
        Assert.Equal(61, Assert.Single(item.Evidence.AttendanceDetails).RecordedWorkingMinutes);
        var duplicate = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            reader.ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollAlreadyConfirmed", duplicate.Code);
        Assert.Single(await reopened.Payrolls.ToListAsync());
        Assert.Single(await reopened.PayrollItems.ToListAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IdentityChangeRejectsStaleAndZeroWorkCanBeConfirmedWithoutRate(bool changeName)
    {
        await using var data = await Seed.CreateAsync();
        var manager = AddManager(data);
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
            service.ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollPreviewChanged", stale.Code);
        Assert.Empty(await data.Db.Payrolls.ToListAsync());
        Assert.Empty(await data.Db.PayrollItems.ToListAsync());
        var saved = await service.ConfirmAsync(new(2026, 12, refreshed.PreviewHash), manager, default);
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
    public async Task ConfirmationRejectsBlockers(string code)
    {
        await using var data = await Seed.CreateAsync();
        var manager = AddManager(data);
        var now = Now;
        if (code != "MissingSalaryRate")
            data.Rate(25000m);
        if (code == "UnfinishedShiftInPeriod")
        {
            data.Shift(new DateOnly(2026, 12, 31), 22, 6);
            now = new DateTime(2026, 12, 31, 17, 0, 0, DateTimeKind.Utc);
        }
        else if (code is not ("MissingEmployeeCode" or "PayrollEmptyPeriod"))
        {
            var shift = data.Shift(Day);
            if (code != "MissingCheckIn")
            {
                var entry = data.Attend(shift, Utc(Day, 1), code == "MissingCheckOut" ? null : 120);
                if (code == "MissingWorkingMinutes")
                {
                    await data.Db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON");
                    data.Db.Entry(entry).Property(a => a.ActualWorkingMinutes).CurrentValue = null;
                }
                if (code == "AttendanceAssignmentMismatch")
                    shift.WorkDate = Day.AddDays(1);
            }
            if (code == "OverlappingAttendance")
                data.Attend(data.Shift(Day, 9, 18), Utc(Day, 2), 60);
            if (code == "PartialLeaveRequiresReview")
                data.Leave(Utc(Day, 4), Utc(Day, 5), "Partial");
            if (code == "AttendanceDuringApprovedLeave")
                data.Leave(Utc(Day, 1), Utc(Day, 10), "Full");
        }
        await data.Db.SaveChangesAsync();
        if (code == "MissingEmployeeCode")
            (await data.Db.EmployeeProfiles.SingleAsync()).EmployeeCode = " ";
        if (code == "PayrollEmptyPeriod")
            (await data.Db.Users.SingleAsync(u => u.Role == UserRole.Employee)).Role = UserRole.Admin;
        var preview = await data.Preview(at: now);
        Assert.Contains(code, preview.BlockingCodes);
        var service = new PayrollService(data.Db, new Clock(now));
        var rejected = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default));
        Assert.Equal("PayrollHasBlockingWarnings", rejected.Code);
        Assert.Equal(0, await data.Db.Payrolls.CountAsync());
        Assert.Equal(0, await data.Db.PayrollItems.CountAsync());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CannotConfirmOpenOrFuturePeriod(int month)
    {
        await using var data = await Seed.CreateAsync();
        var manager = AddManager(data);
        await data.Db.SaveChangesAsync();
        var service = new PayrollService(data.Db, new Clock(Now));
        var error = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(2027, month, new string('A', 64)), manager, default));
        Assert.Equal("PayrollPeriodNotClosed", error.Code);
        Assert.Empty(await data.Db.Payrolls.ToListAsync());
    }

    [Fact]
    public async Task FailureAfterInsertsRollsBackTheWholePayroll()
    {
        var fault = new RejectSavedPayroll();
        await using var data = await Seed.CreateAsync(interceptor: fault);
        var manager = AddManager(data);
        var preview = await data.Preview();
        fault.Enabled = true;
        var service = new PayrollService(data.Db, new Clock(Now));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default));
        Assert.Equal(0, await data.Db.Payrolls.CountAsync());
        Assert.Equal(0, await data.Db.PayrollItems.CountAsync());
    }

    [Fact]
    public async Task AggregateBeyondSqlDecimalPrecisionIsBlockedBeforePersistence()
    {
        await using var data = await Seed.CreateAsync();
        data.Rate(1m);
        var manager = AddManager(data);
        var start = Utc(Day, 1);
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
                Id = Guid.NewGuid(), UserId = userId, EmployeeCode = $"OV{i}", FullName = name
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
            var attendance = new Attendance(assignment, start, start.AddHours(9), start);
            data.Db.Attendances.Add(attendance);
            data.Db.Entry(attendance).Property(a => a.CheckedOutAtUtc).CurrentValue = start.AddMinutes(int.MaxValue);
            data.Db.Entry(attendance).Property(a => a.ActualWorkingMinutes).CurrentValue = int.MaxValue;
        }

        var clock = new DateTime(7000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var preview = await data.Preview(at: clock);
        Assert.True(preview.TotalEstimatedGrossSalary > Payroll.MaxAmount);
        Assert.Contains("PayrollAmountOverflow", preview.BlockingCodes);
        var service = new PayrollService(data.Db, new Clock(clock));
        var rejected = await Assert.ThrowsAsync<PayrollRuleException>(() =>
            service.ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default));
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
        await seed.SaveChangesAsync();
        var preview = await new PayrollService(seed, new Clock(Now)).PreviewPayrollAsync(2026, 12, default);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> Confirm(Guid manager) => Task.Run(async () =>
        {
            await start.Task;
            await using var db = new ApplicationDbContext(options);
            try
            {
                await new PayrollService(db, new Clock(Now))
                    .ConfirmAsync(new(2026, 12, preview.PreviewHash), manager, default);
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
        Assert.Equal(new[] { "Confirmed", "PayrollAlreadyConfirmed" }, (await Task.WhenAll(first, second)).Order());
        Assert.Equal(1, await seed.Payrolls.CountAsync());
        Assert.Equal(1, await seed.PayrollItems.CountAsync());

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
