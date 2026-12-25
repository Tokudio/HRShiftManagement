using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

/// <summary>
/// Bộ test kiểm chứng toàn bộ nghiệp vụ Chấm công & Tính lương:
/// 1. Làm tròn bậc 0.5 giờ (floor(hours * 2) / 2).
/// 2. Quy tắc đi muộn <= 30 phút (không trừ) vs > 30 phút (trừ thực tế).
/// 3. Loại trừ ca thuộc ngày ToDate khi ToDate trùng ngày hiện tại (UTC+7).
/// 4. Chống tính trùng ca khi 2 kỳ lương giao nhau & khóa chỉnh sửa chấm công ca đã chốt lương.
/// 5. Đơn giá theo giờ cho kỳ lương vắt qua 2 tháng.
/// 6. Liên thông đầy đủ 5 trạng thái chấm công (ManualAdjusted, ExcusedAbsence không lương / có lương,
///    UnexcusedAbsence, Cancelled, MissingCheckInOut) từ ManagerAttendanceService sang PayrollService.
/// </summary>
public sealed class PayrollAndAttendanceWorkflowTests
{
    private static readonly DateTime DefaultClockUtc = new(2027, 1, 5, 2, 0, 0, DateTimeKind.Utc); // 09:00 VN 05/01/2027

    [Theory]
    [InlineData(438, 7.0, 175000)] // 7h 18m = 7.3h -> 7.0h × 25,000đ = 175,000đ
    [InlineData(450, 7.5, 187500)] // 7h 30m = 7.5h -> 7.5h × 25,000đ = 187,500đ
    [InlineData(479, 7.5, 187500)] // 7h 59m -> 7.5h × 25,000đ = 187,500đ
    [InlineData(480, 8.0, 200000)] // 8h 00m -> 8.0h × 25,000đ = 200,000đ
    [InlineData(29, 0.0, 0)]       // 29m -> 0.0h -> 0đ
    public async Task HalfHourFloorRoundingProducesExactShiftSalary(int workedMinutes, decimal expectedHours, decimal expectedSalary)
    {
        await using var env = await Env.CreateAsync();
        env.AddRate(25000m, 2026, 12);
        var day = new DateOnly(2026, 12, 10);
        // Ca 08:00 - 17:00 VN (01:00 - 10:00 UTC)
        var assignment = env.AddShift(day, 8, 17);
        env.AddAttendance(assignment, Utc(day, 1, 0), Utc(day, 1, 0).AddMinutes(workedMinutes));
        await env.Db.SaveChangesAsync();

        var preview = await env.PreviewAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15));
        var detail = Assert.Single(Assert.Single(preview.Employees).AttendanceDetails);

        Assert.Equal(workedMinutes, detail.ValidWorkingMinutes);
        Assert.Equal(expectedHours, detail.RoundedHours);
        Assert.Equal(expectedSalary, detail.EstimatedAmount);
        Assert.Equal(expectedSalary, preview.TotalEstimatedGrossSalary);
        Assert.True(preview.CanConfirm);
    }

    [Theory]
    [InlineData(0, 480, 8.0, 200000)]   // Đúng giờ -> 8.0h
    [InlineData(20, 480, 8.0, 200000)]  // Muộn 20 phút (<= 30) -> không trừ -> 8.0h
    [InlineData(30, 480, 8.0, 200000)]  // Muộn đúng 30 phút (<= 30) -> không trừ -> 8.0h
    [InlineData(31, 449, 7.0, 175000)]  // Muộn 31 phút (> 30) -> trừ 31 phút -> 449m = 7.483h -> 7.0h
    [InlineData(45, 435, 7.0, 175000)]  // Muộn 45 phút (> 30) -> trừ 45 phút -> 435m = 7.25h -> 7.0h
    [InlineData(60, 420, 7.0, 175000)]  // Muộn 60 phút (> 30) -> trừ 60 phút -> 420m = 7.0h -> 7.0h
    public async Task LateArrivalRuleGracePeriodAndDeductionWorkCorrectly(
        int lateMinutes, int expectedValidMinutes, decimal expectedRoundedHours, decimal expectedSalary)
    {
        await using var env = await Env.CreateAsync();
        env.AddRate(25000m, 2026, 12);
        var day = new DateOnly(2026, 12, 12);
        // Ca 8 tiếng: 08:00 - 16:00 VN (01:00 - 09:00 UTC)
        var assignment = env.AddShift(day, 8, 16);
        var scheduledStartUtc = Utc(day, 1, 0);
        var scheduledEndUtc = Utc(day, 9, 0);
        env.AddAttendance(assignment, scheduledStartUtc.AddMinutes(lateMinutes), scheduledEndUtc);
        await env.Db.SaveChangesAsync();

        var preview = await env.PreviewAsync(day, day);
        var detail = Assert.Single(Assert.Single(preview.Employees).AttendanceDetails);

        Assert.Equal(lateMinutes, detail.LateMinutes);
        Assert.Equal(expectedValidMinutes, detail.ValidWorkingMinutes);
        Assert.Equal(expectedRoundedHours, detail.RoundedHours);
        Assert.Equal(expectedSalary, detail.EstimatedAmount);
    }

    [Fact]
    public async Task ToDateEqualTodayVnExcludesTodayShiftsAndAllowsConfirmingEarlierDays()
    {
        // Giả lập hiện tại là 2026-12-15 14:00 giờ Việt Nam (= 2026-12-15 07:00 UTC)
        var todayClockUtc = new DateTime(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc);
        await using var env = await Env.CreateAsync(todayClockUtc);
        env.AddRate(25000m, 2026, 12);

        var dec14 = new DateOnly(2026, 12, 14);
        var dec15 = new DateOnly(2026, 12, 15);
        var shift14 = env.AddShift(dec14, 8, 16);
        var shift15 = env.AddShift(dec15, 8, 16);
        env.AddAttendance(shift14, Utc(dec14, 1, 0), Utc(dec14, 9, 0)); // 8.0h -> 200,000đ
        env.AddAttendance(shift15, Utc(dec15, 1, 0), Utc(dec15, 6, 0)); // Hôm nay -> phải bị loại trừ!
        await env.Db.SaveChangesAsync();

        var preview = await env.PreviewAsync(new DateOnly(2026, 12, 1), dec15);

        Assert.True(preview.IsToDateExcludedToday);
        Assert.Equal(new DateOnly(2026, 12, 14), preview.EffectiveToDate);
        Assert.Equal(1, preview.ExcludedTodayShiftsCount);
        Assert.Equal(0, preview.ExcludedAlreadyPaidShiftsCount);
        Assert.True(preview.CanConfirm);

        var employee = Assert.Single(preview.Employees);
        var onlyDetail = Assert.Single(employee.AttendanceDetails);
        Assert.Equal(dec14, onlyDetail.WorkDate);
        Assert.Equal(200000m, preview.TotalEstimatedGrossSalary);

        // Xác nhận chốt bảng lương chỉ chốt đến 14/12, không khóa ca ngày 15/12
        var confirmed = await env.ConfirmAsync(new DateOnly(2026, 12, 1), dec15, preview.PreviewHash);
        Assert.Equal(new DateOnly(2026, 12, 14), confirmed.ToDate);
        Assert.Equal(200000m, confirmed.TotalAmount);

        var paidAssignmentIds = await env.Db.PayrollShiftEntries.Select(e => e.OriginalShiftAssignmentId).ToListAsync();
        Assert.Equal(new[] { shift14.Id }, paidAssignmentIds);
    }

    [Fact]
    public async Task OverlappingPeriodsExcludeAlreadyPaidShiftsAndLockManagerAdjustments()
    {
        await using var env = await Env.CreateAsync();
        env.AddRate(30000m, 2026, 12);

        var dec10 = new DateOnly(2026, 12, 10);
        var dec15 = new DateOnly(2026, 12, 15);
        var dec18 = new DateOnly(2026, 12, 18);

        var shift10 = env.AddShift(dec10, 8, 16);
        var shift15 = env.AddShift(dec15, 8, 16);
        var shift18 = env.AddShift(dec18, 8, 16);

        env.AddAttendance(shift10, Utc(dec10, 1, 0), Utc(dec10, 9, 0)); // 8h * 30k = 240k
        env.AddAttendance(shift15, Utc(dec15, 1, 0), Utc(dec15, 9, 0)); // 8h * 30k = 240k
        env.AddAttendance(shift18, Utc(dec18, 1, 0), Utc(dec18, 9, 0)); // 8h * 30k = 240k
        await env.Db.SaveChangesAsync();

        // Kỳ 1: 01/12 - 15/12 -> thanh toán shift10 và shift15 (480k)
        var preview1 = await env.PreviewAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15));
        Assert.Equal(480000m, preview1.TotalEstimatedGrossSalary);
        Assert.Equal(0, preview1.ExcludedAlreadyPaidShiftsCount);
        var payroll1 = await env.ConfirmAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15), preview1.PreviewHash);
        Assert.Equal(480000m, payroll1.TotalAmount);

        // Kỳ 2 giao nhau: 10/12 - 20/12 -> tự loại trừ 2 ca đã trả (shift10, shift15), chỉ tính shift18 (240k)
        var preview2 = await env.PreviewAsync(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20));
        Assert.Equal(2, preview2.ExcludedAlreadyPaidShiftsCount);
        Assert.Equal(240000m, preview2.TotalEstimatedGrossSalary);
        var detail2 = Assert.Single(Assert.Single(preview2.Employees).AttendanceDetails);
        Assert.Equal(shift18.Id, detail2.OriginalShiftAssignmentId);

        var payroll2 = await env.ConfirmAsync(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20), preview2.PreviewHash);
        Assert.Equal(240000m, payroll2.TotalAmount);
        Assert.Equal(2, await env.Db.Payrolls.CountAsync());
        Assert.Equal(3, await env.Db.PayrollShiftEntries.CountAsync());

        // Quản lý không được sửa chấm công ca đã bị chốt vào bảng lương (shift10)
        var attendanceService = env.CreateAttendanceService();
        var conflict = await Assert.ThrowsAsync<AttendanceConflictException>(() =>
            attendanceService.ManualAdjustAsync(
                shift10.Id,
                new ManualAttendanceAdjustRequest(Utc(dec10, 1, 0), Utc(dec10, 9, 0), "Sửa lại giờ"),
                env.ManagerId,
                default));
        Assert.Contains("đã được chốt vào bảng lương", conflict.Message);

        // Báo cáo chấm công hiển thị IsPayrollLocked = true cho ca đã chốt
        var report = await attendanceService.GetReportAsync(env.EmployeeId, dec10, dec18, 1, 20, default);
        Assert.Equal(3, report.TotalCount);
        Assert.All(report.Items, row => Assert.True(row.IsPayrollLocked));
    }

    [Fact]
    public async Task CrossMonthPayrollAppliesEffectiveHourlyRatePerShiftWorkDate()
    {
        await using var env = await Env.CreateAsync();
        env.AddRate(20000m, 2026, 11); // Tháng 11: 20,000đ/giờ
        env.AddRate(30000m, 2026, 12); // Tháng 12: 30,000đ/giờ

        var nov28 = new DateOnly(2026, 11, 28);
        var dec02 = new DateOnly(2026, 12, 2);

        var shiftNov = env.AddShift(nov28, 8, 16); // 8h × 20,000đ = 160,000đ
        var shiftDec = env.AddShift(dec02, 8, 16); // 8h × 30,000đ = 240,000đ
        env.AddAttendance(shiftNov, Utc(nov28, 1, 0), Utc(nov28, 9, 0));
        env.AddAttendance(shiftDec, Utc(dec02, 1, 0), Utc(dec02, 9, 0));
        await env.Db.SaveChangesAsync();

        var preview = await env.PreviewAsync(new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 5));
        var employee = Assert.Single(preview.Employees);
        Assert.Equal(2, employee.AttendanceDetails.Count);

        var novDetail = employee.AttendanceDetails.Single(d => d.WorkDate == nov28);
        var decDetail = employee.AttendanceDetails.Single(d => d.WorkDate == dec02);

        Assert.Equal(20000m, novDetail.AppliedHourlyRate);
        Assert.Equal(160000m, novDetail.EstimatedAmount);
        Assert.Equal(30000m, decDetail.AppliedHourlyRate);
        Assert.Equal(240000m, decDetail.EstimatedAmount);
        Assert.Equal(400000m, preview.TotalEstimatedGrossSalary);
        Assert.True(preview.CanConfirm);
    }

    [Fact]
    public async Task ManagerAttendanceAdjustmentsLinkCorrectlyIntoPayrollForAllStatuses()
    {
        await using var env = await Env.CreateAsync();
        env.AddRate(25000m, 2026, 12);

        var d1 = new DateOnly(2026, 12, 1); // Thiếu check-in/out -> sau đó Chấm công bù (ManualAdjusted) 8h = 200,000đ
        var d2 = new DateOnly(2026, 12, 2); // Vắng có phép KHÔNG lương (ExcusedAbsence, IsPaidLeave = false) = 0đ
        var d3 = new DateOnly(2026, 12, 3); // Vắng có phép CÓ lương (ExcusedAbsence, IsPaidLeave = true) 8h = 200,000đ
        var d4 = new DateOnly(2026, 12, 4); // Vắng không phép (UnexcusedAbsence) = 0đ
        var d5 = new DateOnly(2026, 12, 5); // Hủy ca (Cancelled) = 0đ

        var s1 = env.AddShift(d1, 8, 16);
        var s2 = env.AddShift(d2, 8, 16);
        var s3 = env.AddShift(d3, 8, 16);
        var s4 = env.AddShift(d4, 8, 16);
        var s5 = env.AddShift(d5, 8, 16);
        await env.Db.SaveChangesAsync();

        // Trước khi Quản lý xử lý: tất cả 5 ca đều MissingCheckInOut -> bị chặn chốt lương
        var blockedPreview = await env.PreviewAsync(d1, d5);
        Assert.False(blockedPreview.CanConfirm);
        Assert.Contains("MissingCheckInOut", blockedPreview.BlockingCodes);

        var attendanceService = env.CreateAttendanceService();

        // 1. Chấm công bù cho d1 (đi muộn 15 phút -> không trừ, làm đủ đến 16:00 VN -> 8.0h = 200,000đ)
        var r1 = await attendanceService.ManualAdjustAsync(
            s1.Id,
            new ManualAttendanceAdjustRequest(Utc(d1, 1, 15), Utc(d1, 9, 0), "Quên bấm check-in, xác nhận từ camera"),
            env.ManagerId,
            default);
        Assert.Equal("ManualAdjusted", r1.Status);
        Assert.Equal("Quên bấm check-in, xác nhận từ camera", r1.AdjustmentReason);

        // 2. Vắng có phép không lương cho d2
        var r2 = await attendanceService.MarkExcusedAbsenceAsync(
            s2.Id,
            new ExcusedAbsenceRequest(false, "Nghỉ việc riêng không hưởng lương"),
            env.ManagerId,
            default);
        Assert.Equal("ExcusedAbsence", r2.Status);
        Assert.False(r2.IsPaidLeave);

        // 3. Vắng có phép hưởng lương cho d3 (ca 8h -> 8.0h × 25,000đ = 200,000đ)
        var r3 = await attendanceService.MarkExcusedAbsenceAsync(
            s3.Id,
            new ExcusedAbsenceRequest(true, "Nghỉ phép năm có hưởng lương"),
            env.ManagerId,
            default);
        Assert.Equal("ExcusedAbsence", r3.Status);
        Assert.True(r3.IsPaidLeave);

        // 4. Vắng không phép cho d4
        var r4 = await attendanceService.MarkUnexcusedAbsenceAsync(
            s4.Id,
            new AttendanceReasonRequest("Tự ý nghỉ không báo"),
            env.ManagerId,
            default);
        Assert.Equal("UnexcusedAbsence", r4.Status);

        // 5. Hủy ca cho d5
        var r5 = await attendanceService.CancelShiftAsync(
            s5.Id,
            new AttendanceReasonRequest("Cửa hàng bảo trì đột xuất"),
            env.ManagerId,
            default);
        Assert.Equal("Cancelled", r5.Status);

        // Kiểm tra lọc trạng thái trên ManagerAttendanceService
        var cancelledOnly = await attendanceService.GetReportAsync(env.EmployeeId, d1, d5, 1, 20, default, status: "Cancelled");
        Assert.Single(cancelledOnly.Items);
        Assert.Equal(s5.Id, cancelledOnly.Items[0].ShiftAssignmentId);

        // Kiểm tra Preview lương sau khi xử lý đủ 5 ca: hết cảnh báo chặn, tổng = 200k + 0 + 200k + 0 + 0 = 400,000đ
        var cleanPreview = await env.PreviewAsync(d1, d5);
        Assert.True(cleanPreview.CanConfirm);
        Assert.Empty(cleanPreview.BlockingCodes);
        Assert.Equal(16.0m, cleanPreview.TotalRoundedHours);
        Assert.Equal(400000m, cleanPreview.TotalEstimatedGrossSalary);

        var details = Assert.Single(cleanPreview.Employees).AttendanceDetails.ToDictionary(d => d.WorkDate);
        Assert.Equal(("ManualAdjusted", 8.0m, 200000m), (details[d1].AttendanceStatus, details[d1].RoundedHours, details[d1].EstimatedAmount));
        Assert.Equal(("ExcusedAbsence", 0.0m, 0m), (details[d2].AttendanceStatus, details[d2].RoundedHours, details[d2].EstimatedAmount));
        Assert.Equal(("ExcusedAbsence", 8.0m, 200000m), (details[d3].AttendanceStatus, details[d3].RoundedHours, details[d3].EstimatedAmount));
        Assert.True(details[d3].IsPaidLeave);
        Assert.Equal(("UnexcusedAbsence", 0.0m, 0m), (details[d4].AttendanceStatus, details[d4].RoundedHours, details[d4].EstimatedAmount));
        Assert.Equal(("Cancelled", 0.0m, 0m), (details[d5].AttendanceStatus, details[d5].RoundedHours, details[d5].EstimatedAmount));

        // Chốt bảng lương thành công với 5 PayrollShiftEntries
        var confirmed = await env.ConfirmAsync(d1, d5, cleanPreview.PreviewHash);
        Assert.Equal(400000m, confirmed.TotalAmount);
        Assert.Equal(5, await env.Db.PayrollShiftEntries.CountAsync());
    }

    private static DateTime Utc(DateOnly date, int hour, int minute) =>
        date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Utc);

    private sealed class Env(
        TestDatabaseFixture fixture,
        Guid employeeId,
        Guid managerId,
        DateTime clockUtc) : IAsyncDisposable
    {
        public HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext Db => fixture.Context;
        public Guid EmployeeId => employeeId;
        public Guid ManagerId => managerId;

        public static async Task<Env> CreateAsync(DateTime? clockUtc = null)
        {
            var fixture = new TestDatabaseFixture();
            await fixture.InitializeAsync();
            var employeeId = Guid.NewGuid();
            var managerId = Guid.NewGuid();

            fixture.Context.Users.AddRange(
                new User
                {
                    Id = employeeId, Email = "nv@workmate.test", FullName = "Nguyễn Văn A",
                    Role = UserRole.Employee, Status = UserStatus.Active, PasswordHash = "fixture"
                },
                new User
                {
                    Id = managerId, Email = "ql@workmate.test", FullName = "Trần Quản Lý",
                    Role = UserRole.Manager, Status = UserStatus.Active, PasswordHash = "fixture"
                });

            fixture.Context.EmployeeProfiles.Add(new EmployeeProfile
            {
                Id = Guid.NewGuid(), UserId = employeeId, EmployeeCode = "NV001", FullName = "Nguyễn Văn A"
            });

            return new Env(fixture, employeeId, managerId, clockUtc ?? DefaultClockUtc);
        }

        public void AddRate(decimal hourlyRate, int year, int month)
        {
            Db.EmployeeSalaryRates.Add(new EmployeeSalaryRate(employeeId, hourlyRate, year, month, "fixture", clockUtc));
        }

        public ShiftAssignment AddShift(DateOnly workDate, int startHour, int endHour)
        {
            var shift = new Shift
            {
                Id = Guid.NewGuid(), Name = $"Ca {startHour:D2}-{endHour:D2}-{Guid.NewGuid():N}",
                StartTime = new TimeOnly(startHour, 0), EndTime = new TimeOnly(endHour, 0),
                MinEmployees = 1, MaxEmployees = 5
            };
            var assignment = new ShiftAssignment
            {
                Id = Guid.NewGuid(), Shift = shift, EmployeeId = employeeId, WorkDate = workDate
            };
            Db.ShiftAssignments.Add(assignment);
            return assignment;
        }

        public Attendance AddAttendance(ShiftAssignment assignment, DateTime checkInUtc, DateTime checkOutUtc)
        {
            var startUtc = assignment.WorkDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                .Add(assignment.Shift.StartTime.ToTimeSpan())
                .AddHours(-7);
            var endUtc = assignment.WorkDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                .Add(assignment.Shift.EndTime.ToTimeSpan())
                .AddHours(-7);
            if (endUtc < startUtc)
                endUtc = endUtc.AddDays(1);
            var record = new Attendance(assignment, startUtc, endUtc, checkInUtc);
            Db.Attendances.Add(record);
            Db.Entry(record).Property(a => a.CheckedOutAtUtc).CurrentValue = checkOutUtc;
            Db.Entry(record).Property(a => a.ActualWorkingMinutes).CurrentValue =
                Math.Max(0, (int)((checkOutUtc - checkInUtc).Ticks / TimeSpan.TicksPerMinute));
            return record;
        }

        public ManagerAttendanceService CreateAttendanceService() =>
            new(Db, new FixedClock(clockUtc));

        public Task<PayrollPreviewResponse> PreviewAsync(DateOnly fromDate, DateOnly toDate) =>
            new PayrollService(Db, new FixedClock(clockUtc)).PreviewPayrollAsync(fromDate, toDate, default);

        public Task<PayrollSummary> ConfirmAsync(DateOnly fromDate, DateOnly toDate, string hash) =>
            new PayrollService(Db, new FixedClock(clockUtc))
                .ConfirmAsync(new ConfirmPayrollRequest(fromDate, toDate, hash), managerId, default);

        public ValueTask DisposeAsync() => fixture.DisposeAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

