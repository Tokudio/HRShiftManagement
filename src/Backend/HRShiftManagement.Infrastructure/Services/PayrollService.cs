using System.Data;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed partial class PayrollService(ApplicationDbContext db, TimeProvider timeProvider) : IPayrollService
{
    public async Task<PayrollPreviewResponse> PreviewPayrollAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        ValidateDateRange(fromDate, toDate);
        var todayVn = ShiftScheduleTime.GetLocalDate(timeProvider.GetUtcNow());
        if (fromDate > todayVn)
            throw new PayrollRuleException("PayrollFuturePeriod", "Không thể xem trước kỳ lương bắt đầu ở tương lai.", 400);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var result = await CalculateAsync(fromDate, toDate, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static void ValidateDateRange(DateOnly fromDate, DateOnly toDate)
    {
        if (fromDate.Year is < 2000 or > 2100 || toDate.Year is < 2000 or > 2100)
            throw new PayrollRuleException("PayrollInvalidPeriod", "Năm của kỳ lương phải từ 2000 đến 2100.", 400);
        if (fromDate > toDate)
            throw new PayrollRuleException("PayrollInvalidPeriod", "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.", 400);
        if (toDate.DayNumber - fromDate.DayNumber > 366)
            throw new PayrollRuleException("PayrollInvalidPeriod", "Khoảng thời gian tính lương tối đa 366 ngày.", 400);
    }

    // Caller sở hữu transaction, gồm cả đọc nguồn và lưu bảng lương khi Confirm.
    private async Task<PayrollPreviewResponse> CalculateAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var generatedAt = timeProvider.GetUtcNow().ToUniversalTime();
        var todayVn = ShiftScheduleTime.GetLocalDate(generatedAt);

        // Quy tắc: Nếu ToDate trùng (hoặc vượt quá) ngày hiện tại theo giờ Việt Nam,
        // loại trừ các ca thuộc ngày hiện tại (và tương lai) khỏi kỳ lương này.
        var isToDateExcludedToday = toDate >= todayVn;
        var effectiveEndDate = isToDateExcludedToday ? todayVn.AddDays(-1) : toDate;
        DateOnly? effectiveToDateNullable = effectiveEndDate >= fromDate ? effectiveEndDate : null;

        var periodEndExclusive = toDate.AddDays(1);
        var effectiveEndExclusive = effectiveToDateNullable.HasValue
            ? effectiveToDateNullable.Value.AddDays(1)
            : fromDate;
        var startUtc = ShiftScheduleTime.GetUtc(fromDate, TimeOnly.MinValue);
        var endUtc = ShiftScheduleTime.GetUtc(effectiveEndExclusive, TimeOnly.MinValue);

        // Đếm số ca thuộc ngày ToDate (hôm nay) bị loại trừ để hiển thị cảnh báo rõ trên UI
        var excludedTodayShiftsCount = 0;
        if (isToDateExcludedToday && toDate == todayVn)
        {
            var todayAssignmentIds = await db.ShiftAssignments.AsNoTracking()
                .Where(a => a.Employee.Role == UserRole.Employee && a.WorkDate == todayVn)
                .Select(a => a.Id)
                .ToListAsync(ct);
            var todayAttendanceAssignmentIds = await db.Attendances.AsNoTracking()
                .Where(a => a.User.Role == UserRole.Employee && a.WorkDate == todayVn)
                .Select(a => a.OriginalShiftAssignmentId)
                .ToListAsync(ct);
            excludedTodayShiftsCount = todayAssignmentIds.Concat(todayAttendanceAssignmentIds).Distinct().Count();
        }

        // Đọc toàn bộ nhân viên trong hệ thống
        var employees = await (
            from user in db.Users.AsNoTracking()
            join profile in db.EmployeeProfiles.AsNoTracking() on user.Id equals profile.UserId into profiles
            from profile in profiles.DefaultIfEmpty()
            where user.Role == UserRole.Employee
            select new
            {
                user.Id,
                Name = profile == null ? user.FullName : profile.FullName,
                user.Status,
                HasProfile = profile != null,
                Code = profile == null ? null : profile.EmployeeCode
            })
            .ToListAsync(ct);

        var rawAssignments = effectiveToDateNullable.HasValue
            ? await db.ShiftAssignments.AsNoTracking().Include(a => a.Shift)
                .Where(a => a.Employee.Role == UserRole.Employee &&
                            a.WorkDate >= fromDate && a.WorkDate <= effectiveToDateNullable.Value)
                .ToListAsync(ct)
            : [];

        var attendanceQuery = db.Attendances.AsNoTracking().Where(a => a.User.Role == UserRole.Employee);
        var rawAttendances = effectiveToDateNullable.HasValue
            ? await attendanceQuery
                .Where(a => a.WorkDate >= fromDate && a.WorkDate <= effectiveToDateNullable.Value)
                .Select(a => new PayrollAttendance(
                    a.Id, a.UserId, a.OriginalShiftAssignmentId,
                    a.ShiftAssignment == null ? null : a.ShiftAssignment.ShiftId,
                    a.ShiftName, a.WorkDate,
                    a.ScheduledStartUtc, a.ScheduledEndUtc,
                    a.CheckedInAtUtc, a.CheckedOutAtUtc, a.ActualWorkingMinutes,
                    a.AdjustmentStatus, a.IsPaidLeave, a.AdjustmentReason,
                    a.ShiftAssignment != null && (a.ShiftAssignment.EmployeeId != a.UserId ||
                        a.ShiftAssignment.WorkDate != a.WorkDate || a.ShiftAssignment.Id != a.OriginalShiftAssignmentId)))
                .ToListAsync(ct)
            : [];

        // Chống tính trùng: loại trừ mọi ca (OriginalShiftAssignmentId) đã được thanh toán ở kỳ trước
        var candidateAssignmentIds = rawAssignments.Select(a => a.Id)
            .Concat(rawAttendances.Select(a => a.AssignmentId))
            .Distinct()
            .ToList();

        var paidAssignmentIds = candidateAssignmentIds.Count > 0
            ? (await db.PayrollShiftEntries.AsNoTracking()
                .Where(e => candidateAssignmentIds.Contains(e.OriginalShiftAssignmentId))
                .Select(e => e.OriginalShiftAssignmentId)
                .ToListAsync(ct))
                .ToHashSet()
            : [];

        var excludedAlreadyPaidShiftsCount = paidAssignmentIds.Count;
        var assignments = rawAssignments.Where(a => !paidAssignmentIds.Contains(a.Id)).ToList();
        var attendances = rawAttendances.Where(a => !paidAssignmentIds.Contains(a.AssignmentId)).ToList();

        // Ca thuộc kỳ khác chỉ dùng để phát hiện chồng lấn chấm công
        var closed = attendances.Where(a => a.CheckedIn.HasValue && a.CheckedOut > a.CheckedIn).ToList();
        var adjacent = new List<PayrollAttendance>();
        if (closed.Count > 0)
        {
            var firstIn = closed.Min(a => a.CheckedIn!.Value);
            var lastOut = closed.Max(a => a.CheckedOut!.Value);
            adjacent = await attendanceQuery
                .Where(a => a.CheckedInAtUtc != null && a.CheckedOutAtUtc != null &&
                            (a.WorkDate < fromDate || a.WorkDate >= effectiveEndExclusive) &&
                            a.CheckedInAtUtc < lastOut && a.CheckedOutAtUtc > firstIn)
                .Select(a => new PayrollAttendance(
                    a.Id, a.UserId, a.OriginalShiftAssignmentId, null,
                    a.ShiftName, a.WorkDate, a.ScheduledStartUtc, a.ScheduledEndUtc,
                    a.CheckedInAtUtc, a.CheckedOutAtUtc, a.ActualWorkingMinutes,
                    a.AdjustmentStatus, a.IsPaidLeave, a.AdjustmentReason, false))
                .ToListAsync(ct);
        }

        var windows = assignments.Select(a =>
        {
            var (opens, closes) = ShiftScheduleTime.GetScheduledWindow(a);
            return new PayrollShift(a.Id, a.EmployeeId, a.ShiftId, a.Shift.Name, a.WorkDate, opens, closes);
        }).ToLookup(a => a.UserId);

        var checkInStarts = attendances.Where(a => a.CheckedIn.HasValue).Select(a => a.CheckedIn!.Value);
        var leaveFrom = checkInStarts.Append(startUtc).Min();
        var scheduledEnds = windows.SelectMany(group => group).Select(a => a.End)
            .Concat(attendances.Select(a => a.End));
        var leaveTo = scheduledEnds.Concat(closed.Select(a => a.CheckedOut!.Value)).Append(endUtc).Max();

        var leaves = effectiveToDateNullable.HasValue
            ? await db.LeaveRequests.AsNoTracking()
                .Where(l => l.User.Role == UserRole.Employee && l.Status == LeaveRequestStatus.Approved &&
                            l.StartTimeUtc < leaveTo && l.EndTimeUtc > leaveFrom)
                .Select(l => new { l.Id, l.UserId, l.StartTimeUtc, l.EndTimeUtc, l.Status })
                .ToListAsync(ct)
            : [];

        // Tải toàn bộ mức lương theo giờ của nhân viên để tra cứu chính xác theo tháng/năm của từng ca (hỗ trợ kỳ vắt qua 2 tháng)
        var maxRateDate = effectiveToDateNullable ?? toDate;
        var maxPeriodKey = maxRateDate.Year * 12 + maxRateDate.Month;
        var allRates = await db.EmployeeSalaryRates.AsNoTracking()
            .Where(r => r.User.Role == UserRole.Employee &&
                        (r.EffectiveYear * 12 + r.EffectiveMonth) <= maxPeriodKey)
            .OrderByDescending(r => r.EffectiveYear)
            .ThenByDescending(r => r.EffectiveMonth)
            .Select(r => new { r.UserId, Rate = new PayrollRate(r.Id, r.HourlyRate, r.EffectiveYear, r.EffectiveMonth) })
            .ToListAsync(ct);

        var ratesByEmployee = allRates.ToLookup(r => r.UserId, r => r.Rate);

        PayrollRate? ResolveRate(Guid userId, DateOnly workDate)
        {
            var targetKey = workDate.Year * 12 + workDate.Month;
            return ratesByEmployee[userId].FirstOrDefault(r => (r.EffectiveYear * 12 + r.EffectiveMonth) <= targetKey);
        }

        var attendanceByEmployee = attendances.ToLookup(a => a.UserId);
        var adjacentByEmployee = adjacent.ToLookup(a => a.UserId);
        var leavesByEmployee = leaves.ToLookup(l => l.UserId, l => new PayrollLeave(
            l.Id, PayrollCalculator.Utc(l.StartTimeUtc), PayrollCalculator.Utc(l.EndTimeUtc), l.Status));

        var result = new List<EmployeePayrollPreview>(employees.Count);
        foreach (var employee in employees.OrderBy(e => e.Id))
        {
            ct.ThrowIfCancellationRequested();
            var defaultRate = ResolveRate(employee.Id, maxRateDate);
            result.Add(PayrollCalculator.Calculate(
                employee.Id, employee.Name, employee.Code, employee.HasProfile, employee.Status,
                windows[employee.Id], attendanceByEmployee[employee.Id], adjacentByEmployee[employee.Id],
                leavesByEmployee[employee.Id],
                date => ResolveRate(employee.Id, date),
                defaultRate,
                generatedAt, startUtc, endUtc));
        }

        var blockingCodes = result.SelectMany(e => e.Warnings)
            .Where(w => w.Severity == PayrollWarningSeverity.Blocking)
            .Select(w => w.Code)
            .ToHashSet(StringComparer.Ordinal);

        if (windows.SelectMany(g => g).Any(s => generatedAt < PayrollCalculator.Utc(s.End)))
            blockingCodes.Add("UnfinishedShiftInPeriod");
        if (result.Count == 0)
            blockingCodes.Add("PayrollEmptyPeriod");

        var includedShiftCount = result.Sum(e => e.AttendanceDetails.Count);
        if (includedShiftCount == 0)
            blockingCodes.Add("PayrollNoUnpaidShifts");

        var total = result.Sum(e => e.EstimatedGrossSalary);
        if (total > Payroll.MaxAmount)
            blockingCodes.Add("PayrollAmountOverflow");

        var codes = blockingCodes.Order(StringComparer.Ordinal).ToArray();
        var hash = PayrollCalculator.Hash(fromDate, toDate, effectiveToDateNullable, result, codes, windows.SelectMany(g => g));

        return new PayrollPreviewResponse(
            fromDate.Year, fromDate.Month, fromDate, toDate, effectiveToDateNullable,
            fromDate, periodEndExclusive,
            isToDateExcludedToday, excludedTodayShiftsCount, excludedAlreadyPaidShiftsCount,
            generatedAt, result.Count,
            result.Sum(e => e.TotalWorkingMinutes),
            result.Sum(e => e.TotalRoundedHours),
            total,
            codes.Length > 0, hash, result, codes, codes.Length == 0,
            null, PayrollCalculator.Version);
    }
}
