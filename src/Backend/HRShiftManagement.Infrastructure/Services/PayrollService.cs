using System.Data;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed partial class PayrollService(ApplicationDbContext db, TimeProvider timeProvider) : IPayrollService
{
    public async Task<PayrollPreviewResponse> PreviewPayrollAsync(int year, int month, CancellationToken ct)
    {
        var start = ValidatePeriod(year, month);
        if (start > ShiftScheduleTime.GetLocalDate(timeProvider.GetUtcNow()))
            throw new PayrollRuleException("PayrollFuturePeriod", "Không thể xem trước kỳ lương tương lai.", 400);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var result = await CalculateAsync(start, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static DateOnly ValidatePeriod(int year, int month)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 2100);
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);

        return new DateOnly(year, month, 1);
    }

    // Caller sở hữu transaction, gồm cả đọc nguồn và lưu bảng lương khi Confirm.
    private async Task<PayrollPreviewResponse> CalculateAsync(DateOnly start, CancellationToken ct)
    {
        var (year, month) = (start.Year, start.Month);
        var end = start.AddMonths(1);
        var startUtc = ShiftScheduleTime.GetUtc(start, TimeOnly.MinValue);
        var endUtc = ShiftScheduleTime.GetUtc(end, TimeOnly.MinValue);

        // Đọc các nguồn trong cùng transaction để tránh ghép dữ liệu trước và sau một lần duyệt phép.
        var existingId = await ConfirmedIdAsync(year, month, ct);
        var employees = await (
            from user in db.Users.AsNoTracking()
            join profile in db.EmployeeProfiles.AsNoTracking() on user.Id equals profile.UserId into profiles
            from profile in profiles.DefaultIfEmpty()
            where user.Role == UserRole.Employee
            select new { user.Id, Name = profile == null ? user.FullName : profile.FullName, user.Status,
                HasProfile = profile != null, Code = profile == null ? null : profile.EmployeeCode })
            .ToListAsync(ct);

        var assignments = await db.ShiftAssignments.AsNoTracking().Include(a => a.Shift)
            .Where(a => a.Employee.Role == UserRole.Employee && a.WorkDate >= start && a.WorkDate < end)
            .ToListAsync(ct);

        var attendanceQuery = db.Attendances.AsNoTracking().Where(a => a.User.Role == UserRole.Employee);
        var attendances = await attendanceQuery.Where(a => a.WorkDate >= start && a.WorkDate < end)
            .Select(a => new PayrollAttendance(a.Id, a.UserId, a.OriginalShiftAssignmentId,
                a.ShiftAssignment == null ? null : a.ShiftAssignment.ShiftId, a.ShiftName, a.WorkDate,
                a.ScheduledStartUtc, a.ScheduledEndUtc, a.CheckedInAtUtc, a.CheckedOutAtUtc, a.ActualWorkingMinutes,
                a.ShiftAssignment != null && (a.ShiftAssignment.EmployeeId != a.UserId ||
                    a.ShiftAssignment.WorkDate != a.WorkDate || a.ShiftAssignment.Id != a.OriginalShiftAssignmentId)))
            .ToListAsync(ct);

        // Ca thuộc kỳ khác chỉ dùng để phát hiện chồng lấn, kể cả khi Check-out vượt ranh giới kỳ.
        var closed = attendances.Where(a => a.CheckedOut > a.CheckedIn).ToList();
        var adjacent = new List<PayrollAttendance>();
        if (closed.Count > 0)
        {
            var firstIn = closed.Min(a => a.CheckedIn);
            var lastOut = closed.Max(a => a.CheckedOut);
            adjacent = await attendanceQuery
                .Where(a => (a.WorkDate < start || a.WorkDate >= end) &&
                            a.CheckedInAtUtc < lastOut && a.CheckedOutAtUtc > firstIn)
                .Select(a => new PayrollAttendance(a.Id, a.UserId, a.OriginalShiftAssignmentId, null,
                    a.ShiftName, a.WorkDate, a.ScheduledStartUtc, a.ScheduledEndUtc,
                    a.CheckedInAtUtc, a.CheckedOutAtUtc, a.ActualWorkingMinutes, false))
                .ToListAsync(ct);
        }

        var windows = assignments.Select(a =>
        {
            var (opens, closes) = ShiftScheduleTime.GetScheduledWindow(a);
            return new PayrollShift(a.Id, a.EmployeeId, a.ShiftId, a.Shift.Name, a.WorkDate, opens, closes);
        }).ToLookup(a => a.UserId);

        var leaveFrom = attendances.Select(a => a.CheckedIn).Append(startUtc).Min();
        var scheduledEnds = windows.SelectMany(group => group).Select(a => a.End)
            .Concat(attendances.Select(a => a.End));
        var leaveTo = scheduledEnds.Concat(closed.Select(a => a.CheckedOut!.Value)).Append(endUtc).Max();
        var leaves = await db.LeaveRequests.AsNoTracking()
            .Where(l => l.User.Role == UserRole.Employee && l.Status == LeaveRequestStatus.Approved &&
                        l.StartTimeUtc < leaveTo && l.EndTimeUtc > leaveFrom)
            .Select(l => new { l.Id, l.UserId, l.StartTimeUtc, l.EndTimeUtc, l.Status }).ToListAsync(ct);

        var ratesInEffect = db.EmployeeSalaryRates.AsNoTracking()
            .Where(r => r.EffectiveYear < year || (r.EffectiveYear == year && r.EffectiveMonth <= month));
        var rates = await ratesInEffect.Where(r => r.User.Role == UserRole.Employee &&
                !ratesInEffect.Any(next => next.UserId == r.UserId &&
                    (next.EffectiveYear > r.EffectiveYear ||
                     (next.EffectiveYear == r.EffectiveYear && next.EffectiveMonth > r.EffectiveMonth))))
            .Select(r => new { r.UserId, Rate = new PayrollRate(r.Id, r.HourlyRate, r.EffectiveYear, r.EffectiveMonth) })
            .ToDictionaryAsync(r => r.UserId, r => r.Rate, ct);

        var generatedAt = timeProvider.GetUtcNow().ToUniversalTime();

        var attendanceByEmployee = attendances.ToLookup(a => a.UserId);
        var adjacentByEmployee = adjacent.ToLookup(a => a.UserId);
        var leavesByEmployee = leaves.ToLookup(l => l.UserId, l => new PayrollLeave(
            l.Id, PayrollCalculator.Utc(l.StartTimeUtc), PayrollCalculator.Utc(l.EndTimeUtc), l.Status));
        var result = new List<EmployeePayrollPreview>(employees.Count);
        foreach (var employee in employees.OrderBy(e => e.Id))
        {
            ct.ThrowIfCancellationRequested();
            result.Add(PayrollCalculator.Calculate(employee.Id, employee.Name, employee.Code, employee.HasProfile, employee.Status,
                windows[employee.Id], attendanceByEmployee[employee.Id], adjacentByEmployee[employee.Id],
                leavesByEmployee[employee.Id], rates.GetValueOrDefault(employee.Id), generatedAt, startUtc, endUtc));
        }

        var blockingCodes = result.SelectMany(e => e.Warnings)
            .Where(w => w.Severity == PayrollWarningSeverity.Blocking).Select(w => w.Code).ToHashSet(StringComparer.Ordinal);
        if (generatedAt < PayrollCalculator.Utc(endUtc))
            blockingCodes.Add("PayrollPeriodNotClosed");
        if (windows.SelectMany(g => g).Any(s => generatedAt < PayrollCalculator.Utc(s.End)))
            blockingCodes.Add("UnfinishedShiftInPeriod");
        if (existingId.HasValue)
            blockingCodes.Add("PayrollAlreadyConfirmed");
        if (result.Count == 0)
            blockingCodes.Add("PayrollEmptyPeriod");
        var total = result.Sum(e => e.EstimatedGrossSalary);
        if (total > Payroll.MaxAmount)
            blockingCodes.Add("PayrollAmountOverflow");
        var codes = blockingCodes.Order(StringComparer.Ordinal).ToArray();
        return new PayrollPreviewResponse(year, month, start, end, generatedAt, result.Count,
            result.Sum(e => e.TotalWorkingMinutes), total, codes.Length > 0,
            PayrollCalculator.Hash(year, month, result, codes, windows.SelectMany(g => g)), result,
            codes, codes.Length == 0, existingId, PayrollCalculator.Version);
    }
}
