using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

// US 3.3 - Theo doi du lieu cham cong cua nhan vien
public sealed class ManagerAttendanceService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : IManagerAttendanceService
{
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

    // 2. Lay bao cao cham cong
    public async Task<ManagerAttendanceResponse> GetReportAsync(
        Guid? employeeId,
        DateOnly? fromDate,
        DateOnly? toDate,
        int page,
        int pageSize,
        CancellationToken ct,
        bool? isLate = null)
    {
        // Khoang ngay mac dinh: 7 ngay gan nhat
        var today = ShiftScheduleTime.GetLocalDate(
            timeProvider.GetUtcNow());

        var from = fromDate ?? today.AddDays(-6);
        var to = toDate ?? today;

        // Kiem tra khoang ngay
        if (from > to)
        {
            throw new ArgumentException(
                "Ngay bat dau phai nho hon hoac bang ngay ket thuc.");
        }

        // Gioi han khoang thoi gian truy van
        if (to.DayNumber - from.DayNumber > 365)
        {
            throw new ArgumentException(
                "Vui long chon khoang thoi gian toi da 366 ngay.");
        }

        // Kiem tra phan trang
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ArgumentException(
                "Thong so phan trang khong hop le.");
        }

        // 3. Lay lich phan ca cua nhan vien
        // Ke ca nhan vien chua Check-in
        var assignmentQuery = db.ShiftAssignments
            .AsNoTracking()
            .Include(a => a.Shift)
            .Include(a => a.Employee)
            .Where(a =>
                a.WorkDate >= from &&
                a.WorkDate <= to);

        // Loc theo nhan vien
        if (employeeId.HasValue)
        {
            assignmentQuery = assignmentQuery.Where(
                a => a.EmployeeId == employeeId.Value);
        }

        var assignments =
            await assignmentQuery.ToListAsync(ct);

        // 4. Lay du lieu cham cong thuc te
        var attendanceQuery = db.Attendances
            .AsNoTracking()
            .Include(a => a.User)
            .Where(a =>
                a.WorkDate >= from &&
                a.WorkDate <= to);

        if (employeeId.HasValue)
        {
            attendanceQuery = attendanceQuery.Where(
                a => a.UserId == employeeId.Value);
        }

        var attendances =
            await attendanceQuery.ToListAsync(ct);

        // Tim cham cong theo ma phan ca goc
        var attendanceByAssignment =
            attendances.ToDictionary(
                a => a.OriginalShiftAssignmentId);

        var seenAssignments = new HashSet<Guid>();

        var rows = new List<ManagerAttendanceRow>(
            assignments.Count + attendances.Count);

        var nowUtc =
            timeProvider.GetUtcNow().UtcDateTime;

        // 5. Duyet cac ca da phan cong
        foreach (var assignment in assignments)
        {
            seenAssignments.Add(assignment.Id);

            attendanceByAssignment.TryGetValue(
                assignment.Id,
                out var attendance);

            // Neu co du lieu cham cong
            if (attendance is not null)
            {
                rows.Add(ToRow(attendance, nowUtc));
                continue;
            }

            // Neu chua Check-in:
            // Lay gio bat dau va ket thuc ca
            var (startUtc, endUtc) =
                ShiftScheduleTime.GetScheduledWindow(
                    assignment);

            // Xac dinh trang thai
            var status = nowUtc < startUtc
                ? "NotStarted"
                : nowUtc >= endUtc
                    ? "MissingCheckIn"
                    : "NotCheckedIn";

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
                status));
        }

        // 6. Giu lich su cham cong ngay ca khi
        // phan cong goc da bi go khoi he thong
        foreach (var attendance in attendances)
        {
            if (seenAssignments.Add(
                    attendance.OriginalShiftAssignmentId))
            {
                rows.Add(ToRow(attendance, nowUtc));
            }
        }

        // 7. Sap xep va phan trang
        var ordered = rows
            .Where(r => isLate is null || r.IsLate == isLate)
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

        // Tra ve ket qua cho Manager
        return new ManagerAttendanceResponse(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    // Chuyen ban ghi cham cong thanh dong bao cao
    private static ManagerAttendanceRow ToRow(
        Attendance attendance,
        DateTime nowUtc)
    {
        string status;

        if (attendance.CheckedOutAtUtc.HasValue)
        {
            status = "Completed";
        }
        else if (nowUtc >= attendance.ScheduledEndUtc)
        {
            status = "MissingCheckOut";
        }
        else
        {
            status = "InProgress";
        }

        return new ManagerAttendanceRow(
            attendance.OriginalShiftAssignmentId,
            attendance.UserId,
            attendance.User.FullName,
            attendance.WorkDate,
            attendance.ShiftName,
            AsUtc(attendance.ScheduledStartUtc),
            AsUtc(attendance.ScheduledEndUtc),
            AsUtc(attendance.CheckedInAtUtc),
            attendance.CheckedOutAtUtc is DateTime checkout
                ? AsUtc(checkout)
                : null,
            status);
    }

    // Chuyen DateTime UTC thanh DateTimeOffset
    private static DateTimeOffset AsUtc(DateTime value)
    {
        return new DateTimeOffset(
            DateTime.SpecifyKind(
                value,
                DateTimeKind.Utc));
    }
}
