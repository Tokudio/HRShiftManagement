using HRShiftManagement.Application.DTOs.Reports;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

// US 6.1 - Xem bao cao nhan su
public sealed class HrReportService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : IHrReportService
{
    // ==========================================
    // 1. LAY BAO CAO NHAN SU
    // ==========================================

    public async Task<HrReportResponse> GetReportAsync(
        HrReportQuery query,
        CancellationToken ct)
    {
        // Kiem tra ngay bat dau va ket thuc
        if (!query.FromDate.HasValue ||
            !query.ToDate.HasValue)
        {
            throw new ArgumentException(
                "Vui lòng chọn đầy đủ khoảng thời gian.");
        }

        var fromDate = query.FromDate.Value;
        var toDate = query.ToDate.Value;

        if (fromDate > toDate)
        {
            throw new ArgumentException(
                "Ngày bắt đầu không được lớn hơn ngày kết thúc.");
        }

        if (fromDate == DateOnly.MinValue ||
            toDate == DateOnly.MaxValue)
        {
            throw new ArgumentException(
                "Khoảng thời gian không hợp lệ.");
        }

        // ==========================================
        // 2. XAC DINH THOI GIAN VIET NAM
        // ==========================================

        var now = timeProvider.GetUtcNow();

        var nowUtc = now.UtcDateTime;

        var today = ShiftScheduleTime.GetLocalDate(now);

        var startUtc = ShiftScheduleTime.GetUtc(
            fromDate,
            TimeOnly.MinValue);

        var endUtc = ShiftScheduleTime.GetUtc(
            toDate.AddDays(1),
            TimeOnly.MinValue);

        var todayStartUtc = ShiftScheduleTime.GetUtc(
            today,
            TimeOnly.MinValue);

        var todayEndUtc = ShiftScheduleTime.GetUtc(
            today.AddDays(1),
            TimeOnly.MinValue);

        // ==========================================
        // 3. LAY DANH SACH PHONG BAN
        // ==========================================

        const string unassigned = "Chưa phân phòng ban";

        var profiles = db.EmployeeProfiles
            .AsNoTracking()
            .Select(e => new
            {
                e.UserId,
                e.Status,
                e.JoinedOn,

                Department =
                    e.Department == null ||
                    e.Department.Trim() == ""
                        ? unassigned
                        : e.Department.Trim()
            });

        var departmentOptions = await profiles
            .Select(e => e.Department)
            .Distinct()
            .OrderBy(d => d)
            .ToListAsync(ct);

        // ==========================================
        // 4. LOC NHAN VIEN THEO PHONG BAN
        // ==========================================

        if (!string.IsNullOrWhiteSpace(query.Department))
        {
            var department = query.Department.Trim();

            profiles = profiles.Where(
                e => e.Department == department);
        }

        var employees = await profiles
            .ToListAsync(ct);

        // Lay ID tai khoan cua nhan vien
        var employeeIds = employees
            .Where(e => e.UserId.HasValue)
            .Select(e => e.UserId!.Value)
            .Distinct()
            .ToArray();

        // ==========================================
        // 5. THONG KE NHAN VIEN DANG LAM
        // ==========================================

        var workingIds = new HashSet<Guid>();

        var leaveTodayIds = new HashSet<Guid>();

        if (employeeIds.Length > 0)
        {
            var working = await db.Attendances
                .AsNoTracking()
                .Where(a =>
                    employeeIds.Contains(a.UserId) &&
                    a.CheckedInAtUtc != null &&
                    a.CheckedInAtUtc <= nowUtc &&
                    a.CheckedOutAtUtc == null &&
                    a.ScheduledEndUtc > nowUtc)
                .Select(a => a.UserId)
                .Distinct()
                .ToListAsync(ct);

            workingIds = working.ToHashSet();

            // ======================================
            // 6. NHAN VIEN NGHI PHEP HOM NAY
            // ======================================

            var leaveToday = await db.LeaveRequests
                .AsNoTracking()
                .Where(l =>
                    employeeIds.Contains(l.UserId) &&
                    l.Status == LeaveRequestStatus.Approved &&
                    l.StartTimeUtc < todayEndUtc &&
                    l.EndTimeUtc > todayStartUtc)
                .Select(l => l.UserId)
                .Distinct()
                .ToListAsync(ct);

            leaveTodayIds = leaveToday.ToHashSet();

            // Tranh dem trung nhan vien dang lam
            leaveTodayIds.ExceptWith(workingIds);
        }

        // ==========================================
        // 7. THONG KE TONG QUAN NHAN SU
        // ==========================================

        var totalEmployees = employees.Count;

        var workingEmployees = workingIds.Count;

        var onLeaveToday = leaveTodayIds.Count;

        var restingEmployees =
            totalEmployees
            - workingEmployees
            - onLeaveToday;

        var employeeSummary = new HrEmployeeSummary(
            TotalEmployees: totalEmployees,

            ActiveEmployees: employees.Count(
                e => e.Status == UserStatus.Active),

            InactiveEmployees: employees.Count(
                e => e.Status == UserStatus.Inactive),

            LockedEmployees: employees.Count(
                e => e.Status == UserStatus.Locked),

            NewEmployees: employees.Count(e =>
                e.JoinedOn.HasValue &&
                e.JoinedOn.Value >= fromDate &&
                e.JoinedOn.Value <= toDate),

            WorkingEmployees: workingEmployees,

            RestingEmployees: restingEmployees,

            OnLeaveToday: onLeaveToday
        );

        // ==========================================
        // 8. THONG KE CHAM CONG
        // ==========================================

        var attendanceSummary =
            await GetAttendanceSummaryAsync(
                employeeIds,
                fromDate,
                toDate,
                nowUtc,
                ct);

        // ==========================================
        // 9. THONG KE NGHI PHEP
        // ==========================================

        var leaveSummary =
            await GetLeaveSummaryAsync(
                employeeIds,
                startUtc,
                endUtc,
                ct);

        // ==========================================
        // 10. THONG KE THEO PHONG BAN
        // ==========================================

        var departments = employees
            .GroupBy(
                e => e.Department,
                StringComparer.OrdinalIgnoreCase)
            .Select(g => new HrDepartmentSummary(
                Department: g.Key,

                TotalEmployees: g.Count(),

                ActiveEmployees: g.Count(
                    e => e.Status == UserStatus.Active),

                InactiveEmployees: g.Count(
                    e => e.Status == UserStatus.Inactive),

                LockedEmployees: g.Count(
                    e => e.Status == UserStatus.Locked),

                NewEmployees: g.Count(e =>
                    e.JoinedOn.HasValue &&
                    e.JoinedOn.Value >= fromDate &&
                    e.JoinedOn.Value <= toDate)
            ))
            .OrderBy(d => d.Department)
            .ToList();

        // ==========================================
        // 11. TRA VE KET QUA BAO CAO
        // ==========================================

        return new HrReportResponse(
            FromDate: fromDate,
            ToDate: toDate,
            Employees: employeeSummary,
            Attendance: attendanceSummary,
            Leave: leaveSummary,
            Departments: departments,
            DepartmentOptions: departmentOptions
        );
    }

    // ==============================================
    // 12. XU LY THONG KE CHAM CONG
    // ==============================================

    private async Task<HrAttendanceSummary>
        GetAttendanceSummaryAsync(
            Guid[] employeeIds,
            DateOnly fromDate,
            DateOnly toDate,
            DateTime nowUtc,
            CancellationToken ct)
    {
        if (employeeIds.Length == 0)
        {
            return new HrAttendanceSummary(
                0, 0, 0, 0, 0, 0, 0);
        }

        // Lay du lieu cham cong
        var attendance = await db.Attendances
            .AsNoTracking()
            .Where(a =>
                employeeIds.Contains(a.UserId) &&
                a.WorkDate >= fromDate &&
                a.WorkDate <= toDate)
            .GroupBy(a => 1)
            .Select(g => new
            {
                CheckedInShifts = g.Count(a => a.CheckedInAtUtc != null),

                CompletedShifts = g.Count(a =>
                    a.CheckedOutAtUtc != null),

                LateCheckIns = g.Count(a =>
                    a.CheckedInAtUtc != null &&
                    a.CheckedInAtUtc >
                    a.ScheduledStartUtc),

                MissingCheckOuts = g.Count(a =>
                    a.CheckedInAtUtc != null &&
                    a.CheckedOutAtUtc == null &&
                    a.ScheduledEndUtc <= nowUtc),

                TotalWorkingMinutes = g.Sum(a =>
                    (long)(a.ActualWorkingMinutes ?? 0))
            })
            .FirstOrDefaultAsync(ct);

        // Lay cac ca chua check-in
        var uncheckedAssignments =
            await db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Where(a =>
                    employeeIds.Contains(a.EmployeeId) &&
                    a.WorkDate >= fromDate &&
                    a.WorkDate <= toDate &&
                    !db.Attendances.Any(t =>
                        t.OriginalShiftAssignmentId == a.Id))
                .ToListAsync(ct);

        // Xu ly ca chua cham cong va ca qua dem
        var missingCheckIns = 0;

        foreach (var assignment in uncheckedAssignments)
        {
            var (_, endShiftUtc) =
                ShiftScheduleTime.GetScheduledWindow(
                    assignment);

            // Chi tinh thieu check-in khi da het ca
            if (nowUtc >= endShiftUtc)
            {
                missingCheckIns++;
            }
        }

        var checkedInShifts =
            attendance?.CheckedInShifts ?? 0;

        var assignedShifts =
            checkedInShifts + uncheckedAssignments.Count;

        return new HrAttendanceSummary(
            AssignedShifts: assignedShifts,

            CheckedInShifts: checkedInShifts,

            CompletedShifts:
                attendance?.CompletedShifts ?? 0,

            LateCheckIns:
                attendance?.LateCheckIns ?? 0,

            MissingCheckIns: missingCheckIns,

            MissingCheckOuts:
                attendance?.MissingCheckOuts ?? 0,

            TotalWorkingMinutes:
                attendance?.TotalWorkingMinutes ?? 0L
        );
    }

    // ==============================================
    // 13. XU LY THONG KE NGHI PHEP
    // ==============================================

    private async Task<HrLeaveSummary>
        GetLeaveSummaryAsync(
            Guid[] employeeIds,
            DateTime startUtc,
            DateTime endUtc,
            CancellationToken ct)
    {
        if (employeeIds.Length == 0)
        {
            return new HrLeaveSummary(0, 0, 0);
        }

        // Lay don nghi phep giao voi khoang ngay chon
        var leave = await db.LeaveRequests
            .AsNoTracking()
            .Where(l =>
                employeeIds.Contains(l.UserId) &&
                l.StartTimeUtc < endUtc &&
                l.EndTimeUtc > startUtc)
            .GroupBy(l => 1)
            .Select(g => new
            {
                PendingRequests = g.Count(l =>
                    l.Status == LeaveRequestStatus.Pending),

                ApprovedRequests = g.Count(l =>
                    l.Status == LeaveRequestStatus.Approved),

                RejectedRequests = g.Count(l =>
                    l.Status == LeaveRequestStatus.Rejected)
            })
            .FirstOrDefaultAsync(ct);

        return new HrLeaveSummary(
            PendingRequests:
                leave?.PendingRequests ?? 0,

            ApprovedRequests:
                leave?.ApprovedRequests ?? 0,

            RejectedRequests:
                leave?.RejectedRequests ?? 0
        );
    }
}