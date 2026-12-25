using System.Data;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

// US 3.3 - Theo doi & dieu chinh du lieu cham cong cua nhan vien
public sealed class ManagerAttendanceService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : IManagerAttendanceService
{
    private static readonly HashSet<string> ValidStatusFilters = new(StringComparer.OrdinalIgnoreCase)
    {
        "Valid",
        "MissingCheckInOut",
        "ManualAdjusted",
        "ExcusedAbsence",
        "UnexcusedAbsence",
        "Cancelled",
        "NotStarted",
        "InProgress"
    };

    // 1. Lay danh sach nhan vien cho bo loc
    public async Task<IReadOnlyList<AttendanceEmployeeOption>>
        GetEmployeesAsync(CancellationToken ct)
    {
        return await db.Users
            .AsNoTracking()
            .Where(u => u.Role == UserRole.Employee)
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Id)
            .Select(u => new AttendanceEmployeeOption(
                u.Id,
                u.FullName))
            .ToListAsync(ct);
    }

    // 2. Lay bao cao cham cong (nen ShiftAssignments left join Attendances & Approved LeaveRequests)
    public async Task<ManagerAttendanceResponse> GetReportAsync(
        Guid? employeeId,
        DateOnly? fromDate,
        DateOnly? toDate,
        int page,
        int pageSize,
        CancellationToken ct,
        bool? isLate = null,
        string? status = null)
    {
        var today = ShiftScheduleTime.GetLocalDate(timeProvider.GetUtcNow());

        var from = fromDate ?? today.AddDays(-6);
        var to = toDate ?? today;

        if (from > to)
        {
            throw new ArgumentException("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.");
        }

        if (to.DayNumber - from.DayNumber > 365)
        {
            throw new ArgumentException("Vui lòng chọn khoảng thời gian tối đa 366 ngày.");
        }

        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ArgumentException("Thông số phân trang không hợp lệ.");
        }

        var normalizedStatus = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        if (normalizedStatus is not null && !ValidStatusFilters.Contains(normalizedStatus))
        {
            throw new ArgumentException("Trạng thái lọc chấm công không hợp lệ.");
        }

        // 3. Lay lich phan ca cua nhan vien (ke ca ca chua Check-in)
        var assignmentQuery = db.ShiftAssignments
            .AsNoTracking()
            .Include(a => a.Shift)
            .Include(a => a.Employee)
            .Where(a => a.WorkDate >= from && a.WorkDate <= to);

        if (employeeId.HasValue)
        {
            assignmentQuery = assignmentQuery.Where(a => a.EmployeeId == employeeId.Value);
        }

        var assignments = await assignmentQuery.ToListAsync(ct);

        // 4. Lay du lieu cham cong / dieu chinh thuc te
        var attendanceQuery = db.Attendances
            .AsNoTracking()
            .Include(a => a.User)
            .Where(a => a.WorkDate >= from && a.WorkDate <= to);

        if (employeeId.HasValue)
        {
            attendanceQuery = attendanceQuery.Where(a => a.UserId == employeeId.Value);
        }

        var attendances = await attendanceQuery.ToListAsync(ct);

        // Lay ten nguoi dieu chinh
        var adjusterIds = attendances
            .Where(a => a.AdjustedByUserId.HasValue)
            .Select(a => a.AdjustedByUserId!.Value)
            .Distinct()
            .ToList();
        var adjusterNames = adjusterIds.Count > 0
            ? await db.Users.AsNoTracking()
                .Where(u => adjusterIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, ct)
            : new Dictionary<Guid, string>();

        // Lay trang thai khoa luong (ca da chot bang luong)
        var allAssignmentIds = assignments.Select(a => a.Id)
            .Concat(attendances.Select(a => a.OriginalShiftAssignmentId))
            .Distinct()
            .ToList();
        var lockedAssignmentIds = allAssignmentIds.Count > 0
            ? (await db.PayrollShiftEntries.AsNoTracking()
                .Where(e => allAssignmentIds.Contains(e.OriginalShiftAssignmentId))
                .Select(e => e.OriginalShiftAssignmentId)
                .ToListAsync(ct))
                .ToHashSet()
            : [];

        // Lay don nghi phep da duyet trong khoang ngay
        var fromUtc = ShiftScheduleTime.GetUtc(from, TimeOnly.MinValue);
        var toUtc = ShiftScheduleTime.GetUtc(to.AddDays(1), TimeOnly.MinValue);
        var leaveQuery = db.LeaveRequests.AsNoTracking()
            .Where(l => l.Status == LeaveRequestStatus.Approved &&
                        l.StartTimeUtc < toUtc && l.EndTimeUtc > fromUtc);
        if (employeeId.HasValue)
        {
            leaveQuery = leaveQuery.Where(l => l.UserId == employeeId.Value);
        }
        var approvedLeaves = await leaveQuery
            .Select(l => new { l.UserId, l.StartTimeUtc, l.EndTimeUtc })
            .ToListAsync(ct);
        var leavesByUser = approvedLeaves.ToLookup(l => l.UserId);

        var attendanceByAssignment = attendances.ToDictionary(a => a.OriginalShiftAssignmentId);
        var seenAssignments = new HashSet<Guid>();
        var rows = new List<ManagerAttendanceRow>(assignments.Count + attendances.Count);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        foreach (var assignment in assignments)
        {
            seenAssignments.Add(assignment.Id);
            var isLocked = lockedAssignmentIds.Contains(assignment.Id);

            if (attendanceByAssignment.TryGetValue(assignment.Id, out var attendance))
            {
                rows.Add(ToRow(attendance, nowUtc, adjusterNames, isLocked));
                continue;
            }

            var (startUtc, endUtc) = ShiftScheduleTime.GetScheduledWindow(assignment);
            var hasApprovedFullLeave = IsFullyCoveredByLeave(startUtc, endUtc, leavesByUser[assignment.EmployeeId]
                .Select(l => (l.StartTimeUtc, l.EndTimeUtc)));

            var computedStatus = hasApprovedFullLeave
                ? "ExcusedAbsence"
                : nowUtc < startUtc
                    ? "NotStarted"
                    : "MissingCheckInOut";

            rows.Add(new ManagerAttendanceRow(
                assignment.Id,
                assignment.EmployeeId,
                assignment.Employee.FullName,
                assignment.WorkDate,
                assignment.Shift.Name,
                AsUtc(startUtc),
                AsUtc(endUtc),
                null,
                null,
                computedStatus,
                null,
                false,
                hasApprovedFullLeave ? "Nghỉ phép đã duyệt" : null,
                null,
                null,
                isLocked));
        }

        // Giu lich su cham cong ngay ca khi phan cong goc da bi go khoi he thong
        foreach (var attendance in attendances)
        {
            if (seenAssignments.Add(attendance.OriginalShiftAssignmentId))
            {
                var isLocked = lockedAssignmentIds.Contains(attendance.OriginalShiftAssignmentId);
                rows.Add(ToRow(attendance, nowUtc, adjusterNames, isLocked));
            }
        }

        var filtered = rows.Where(r =>
            (isLate is null || r.IsLate == isLate) &&
            (normalizedStatus is null || MatchesStatusFilter(r.Status, normalizedStatus)));

        var ordered = filtered
            .OrderByDescending(r => r.WorkDate)
            .ThenBy(r => r.EmployeeName)
            .ThenBy(r => r.ScheduledStartUtc)
            .ThenBy(r => r.ShiftAssignmentId)
            .ToList();

        var totalCount = ordered.Count;
        var items = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new ManagerAttendanceResponse(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    public Task<ManagerAttendanceRow> ManualAdjustAsync(
        Guid shiftAssignmentId,
        ManualAttendanceAdjustRequest request,
        Guid managerId,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Dữ liệu chấm công bù không hợp lệ.");

        return AdjustShiftAsync(shiftAssignmentId, managerId, (attendance, nowUtc) =>
        {
            attendance.ApplyManualAdjustment(
                request.CheckInAtUtc.UtcDateTime,
                request.CheckOutAtUtc.UtcDateTime,
                request.Reason,
                managerId,
                nowUtc);
        }, ct);
    }

    public Task<ManagerAttendanceRow> MarkExcusedAbsenceAsync(
        Guid shiftAssignmentId,
        ExcusedAbsenceRequest request,
        Guid managerId,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Dữ liệu vắng có phép không hợp lệ.");

        return AdjustShiftAsync(shiftAssignmentId, managerId, (attendance, nowUtc) =>
        {
            attendance.ApplyStatusAdjustment(
                AttendanceAdjustmentStatus.ExcusedAbsence,
                request.IsPaidLeave,
                request.Reason,
                managerId,
                nowUtc);
        }, ct);
    }

    public Task<ManagerAttendanceRow> MarkUnexcusedAbsenceAsync(
        Guid shiftAssignmentId,
        AttendanceReasonRequest request,
        Guid managerId,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Dữ liệu vắng không phép không hợp lệ.");

        return AdjustShiftAsync(shiftAssignmentId, managerId, (attendance, nowUtc) =>
        {
            attendance.ApplyStatusAdjustment(
                AttendanceAdjustmentStatus.UnexcusedAbsence,
                false,
                request.Reason,
                managerId,
                nowUtc);
        }, ct);
    }

    public Task<ManagerAttendanceRow> CancelShiftAsync(
        Guid shiftAssignmentId,
        AttendanceReasonRequest request,
        Guid managerId,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Dữ liệu hủy ca không hợp lệ.");

        return AdjustShiftAsync(shiftAssignmentId, managerId, (attendance, nowUtc) =>
        {
            attendance.ApplyStatusAdjustment(
                AttendanceAdjustmentStatus.Cancelled,
                false,
                request.Reason,
                managerId,
                nowUtc);
        }, ct);
    }

    private async Task<ManagerAttendanceRow> AdjustShiftAsync(
        Guid shiftAssignmentId,
        Guid managerId,
        Action<Attendance, DateTime> mutate,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await PayrollWriteLock.AcquireAsync(db, ct);

        var manager = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u =>
                u.Id == managerId &&
                u.Role == UserRole.Manager &&
                u.Status == UserStatus.Active, ct)
            ?? throw new UnauthorizedAccessException("Phiên Quản lý không hợp lệ hoặc đã bị khóa.");

        // Chặn chỉnh sửa nếu ca làm việc đã bị chốt vào bảng lương chính thức
        if (await db.PayrollShiftEntries.AsNoTracking()
                .AnyAsync(e => e.OriginalShiftAssignmentId == shiftAssignmentId, ct))
        {
            throw new AttendanceConflictException(
                "Ca làm việc này đã được chốt vào bảng lương chính thức nên không thể chỉnh sửa.");
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var attendance = await db.Attendances
            .Include(a => a.User)
            .FirstOrDefaultAsync(a => a.OriginalShiftAssignmentId == shiftAssignmentId, ct);

        string employeeName;
        if (attendance is null)
        {
            var assignment = await db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Include(a => a.Employee)
                .FirstOrDefaultAsync(a => a.Id == shiftAssignmentId, ct)
                ?? throw new KeyNotFoundException("Không tìm thấy ca phân công để điều chỉnh chấm công.");

            var (startUtc, endUtc) = ShiftScheduleTime.GetScheduledWindow(assignment);
            attendance = Attendance.CreateForAdjustment(assignment, startUtc, endUtc, managerId, nowUtc);
            mutate(attendance, nowUtc);
            db.Attendances.Add(attendance);
            employeeName = assignment.Employee.FullName;
        }
        else
        {
            mutate(attendance, nowUtc);
            employeeName = attendance.User.FullName;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var adjusterNames = new Dictionary<Guid, string> { [managerId] = manager.FullName };
        var row = ToRow(attendance, nowUtc, adjusterNames, isLocked: false);
        return row with { EmployeeName = employeeName };
    }

    private static bool MatchesStatusFilter(string rowStatus, string filter)
    {
        if (string.Equals(rowStatus, filter, StringComparison.OrdinalIgnoreCase))
            return true;

        // Tương thích ngược nếu lọc Valid đối với Completed cũ
        if (string.Equals(filter, "Valid", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(rowStatus, "Completed", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static bool IsFullyCoveredByLeave(
        DateTime startUtc,
        DateTime endUtc,
        IEnumerable<(DateTime StartUtc, DateTime EndUtc)> leaves)
    {
        var coveredUntil = startUtc;
        foreach (var leave in leaves
            .Where(l => l.StartUtc < endUtc && l.EndUtc > startUtc)
            .OrderBy(l => l.StartUtc)
            .ThenBy(l => l.EndUtc))
        {
            if (leave.StartUtc > coveredUntil)
                break;
            if (leave.EndUtc > coveredUntil)
                coveredUntil = leave.EndUtc;
            if (coveredUntil >= endUtc)
                return true;
        }

        return false;
    }

    private static ManagerAttendanceRow ToRow(
        Attendance attendance,
        DateTime nowUtc,
        IReadOnlyDictionary<Guid, string> adjusterNames,
        bool isLocked)
    {
        string status = attendance.AdjustmentStatus switch
        {
            AttendanceAdjustmentStatus.ManualAdjusted => "ManualAdjusted",
            AttendanceAdjustmentStatus.ExcusedAbsence => "ExcusedAbsence",
            AttendanceAdjustmentStatus.UnexcusedAbsence => "UnexcusedAbsence",
            AttendanceAdjustmentStatus.Cancelled => "Cancelled",
            _ => attendance.CheckedInAtUtc.HasValue && attendance.CheckedOutAtUtc.HasValue
                ? "Valid"
                : attendance.CheckedInAtUtc.HasValue && nowUtc < attendance.ScheduledEndUtc
                    ? "InProgress"
                    : "MissingCheckInOut"
        };

        string? adjustedByName = attendance.AdjustedByUserId is { } adjId &&
                                 adjusterNames.TryGetValue(adjId, out var name)
            ? name
            : null;

        return new ManagerAttendanceRow(
            attendance.OriginalShiftAssignmentId,
            attendance.UserId,
            attendance.User?.FullName ?? string.Empty,
            attendance.WorkDate,
            attendance.ShiftName,
            AsUtc(attendance.ScheduledStartUtc),
            AsUtc(attendance.ScheduledEndUtc),
            attendance.CheckedInAtUtc is { } checkIn ? AsUtc(checkIn) : null,
            attendance.CheckedOutAtUtc is { } checkout ? AsUtc(checkout) : null,
            status,
            attendance.Id,
            attendance.IsPaidLeave,
            attendance.AdjustmentReason,
            adjustedByName,
            attendance.AdjustedAtUtc is { } adjAt ? AsUtc(adjAt) : null,
            isLocked);
    }

    private static DateTimeOffset AsUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
