using HRShiftManagement.Application.DTOs.Performance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

// US 5.3 - Theo doi hieu suat nhan vien
public sealed class ManagerPerformanceService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : IManagerPerformanceService
{
    // Chi so mac dinh khi chua co du lieu
    private static readonly EmployeePerformanceMetrics
        EmptyMetrics = new(
            0, 0, 0, 0, 0, 0, 0, 0);

    // ==========================================
    // 1. LAY DANH SACH NHAN VIEN
    // ==========================================

    public async Task<IReadOnlyList<PerformanceEmployeeOption>>
        GetEmployeesAsync(CancellationToken ct)
    {
        return await db.Users
            .AsNoTracking()
            .Where(u => u.Role == UserRole.Employee)
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Id)
            .Select(u => new PerformanceEmployeeOption(
                u.Id,
                u.FullName))
            .ToListAsync(ct);
    }

    // ==========================================
    // 2. LAY BAO CAO HIEU SUAT
    // ==========================================

    public async Task<ManagerPerformanceResponse> GetReportAsync(
        ManagerPerformanceQuery query,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Kiem tra ngay bat dau va ngay ket thuc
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
                "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.");
        }

        // Kiem tra phan trang
        if (query.Page is < 1 or > 1000000 ||
            query.PageSize is < 1 or > 100)
        {
            throw new ArgumentException(
                "Thông số phân trang không hợp lệ.");
        }

        // ======================================
        // 3. TINH KHOANG THOI GIAN KY TRUOC
        // ======================================

        int totalDays =
            toDate.DayNumber - fromDate.DayNumber + 1;

        if (fromDate.DayNumber < totalDays ||
            toDate == DateOnly.MaxValue)
        {
            throw new ArgumentException(
                "Khoảng thời gian không hợp lệ để so sánh.");
        }

        var previousFromDate =
            fromDate.AddDays(-totalDays);

        var previousToDate =
            fromDate.AddDays(-1);

        // ======================================
        // 4. LOC DANH SACH NHAN VIEN
        // ======================================

        var employeeQuery = db.Users
            .AsNoTracking()
            .Where(u => u.Role == UserRole.Employee);

        // Loc theo nhan vien duoc chon
        if (query.EmployeeId.HasValue)
        {
            employeeQuery = employeeQuery.Where(
                u => u.Id == query.EmployeeId.Value);
        }

        // Tong so nhan vien
        var totalCount =
            await employeeQuery.CountAsync(ct);

        // Lay thong tin nhan vien va ma nhan vien
        var employees = await employeeQuery
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(u => new
            {
                u.Id,
                u.FullName,

                EmployeeCode = db.EmployeeProfiles
                    .Where(p => p.UserId == u.Id)
                    .Select(p => p.EmployeeCode)
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        // Lay danh sach ID nhan vien tren trang
        var employeeIds = employees
            .Select(e => e.Id)
            .ToArray();

        var nowUtc =
            timeProvider.GetUtcNow().UtcDateTime;

        // ======================================
        // 5. TINH HIEU SUAT KY HIEN TAI
        // ======================================

        var currentMetrics = await LoadMetricsAsync(
            employeeIds,
            fromDate,
            toDate,
            nowUtc,
            ct);

        // ======================================
        // 6. TINH HIEU SUAT KY TRUOC
        // ======================================

        var previousMetrics = await LoadMetricsAsync(
            employeeIds,
            previousFromDate,
            previousToDate,
            nowUtc,
            ct);

        // ======================================
        // 7. TONG HOP KET QUA
        // ======================================

        var items = employees
            .Select(e => new EmployeePerformanceRow(
                e.Id,
                e.EmployeeCode,
                e.FullName,

                currentMetrics.GetValueOrDefault(
                    e.Id, EmptyMetrics),

                previousMetrics.GetValueOrDefault(
                    e.Id)
            ))
            .ToList();

        return new ManagerPerformanceResponse(
            fromDate,
            toDate,
            previousFromDate,
            previousToDate,
            items,
            totalCount,
            query.Page,
            query.PageSize);
    }

    // ==========================================
    // 8. TINH CAC CHI SO HIEU SUAT
    // ==========================================

    private async Task<
        Dictionary<Guid, EmployeePerformanceMetrics>>
        LoadMetricsAsync(
            Guid[] employeeIds,
            DateOnly fromDate,
            DateOnly toDate,
            DateTime nowUtc,
            CancellationToken ct)
    {
        var result =
            new Dictionary<Guid, EmployeePerformanceMetrics>();

        if (employeeIds.Length == 0)
            return result;

        // ======================================
        // 9. THONG KE DU LIEU CHAM CONG
        // ======================================

        var attendances = await db.Attendances
            .AsNoTracking()
            .Where(a =>
                employeeIds.Contains(a.UserId) &&
                a.WorkDate >= fromDate &&
                a.WorkDate <= toDate)
            .GroupBy(a => a.UserId)
            .Select(g => new
            {
                UserId = g.Key,

                // Tong so ca da check-in
                CheckedInShifts = g.Count(a => a.CheckedInAtUtc != null),

                // So ca da hoan thanh
                CompletedShifts = g.Count(a =>
                    a.CheckedOutAtUtc != null),

                // So lan di tre
                LateCheckIns = g.Count(a =>
                    a.CheckedInAtUtc != null &&
                    a.CheckedInAtUtc >
                    a.ScheduledStartUtc),

                // Het ca nhung chua check-out
                MissingCheckOuts = g.Count(a =>
                    a.CheckedInAtUtc != null &&
                    a.CheckedOutAtUtc == null &&
                    a.ScheduledEndUtc <= nowUtc),

                // Tong so phut lam viec thuc te
                TotalWorkingMinutes = g.Sum(a =>
                    (long)(a.ActualWorkingMinutes ?? 0))
            })
            .ToDictionaryAsync(a => a.UserId, ct);

        // ======================================
        // 10. LAY CAC CA CHUA CHECK-IN
        // ======================================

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

        // Nhom cac ca theo tung nhan vien
        var assignmentsByEmployee =
            uncheckedAssignments.ToLookup(
                a => a.EmployeeId);

        // ======================================
        // 11. THONG KE HUY HIEU VA DIEM
        // ======================================

        // Chuyen ngay Viet Nam sang UTC
        var startUtc = ShiftScheduleTime.GetUtc(
            fromDate,
            TimeOnly.MinValue);

        var endUtc = ShiftScheduleTime.GetUtc(
            toDate.AddDays(1),
            TimeOnly.MinValue);

        var achievements =
            await db.Set<EmployeeBadge>()
                .AsNoTracking()
                .Where(b =>
                    employeeIds.Contains(b.UserId) &&
                    b.AwardedAtUtc >= startUtc &&
                    b.AwardedAtUtc < endUtc)
                .GroupBy(b => b.UserId)
                .Select(g => new
                {
                    UserId = g.Key,

                    // Tong so huy hieu
                    BadgesEarned = g.Count(),

                    // Tong diem thanh tich
                    AwardedPoints = g.Sum(b =>
                        (long)b.AwardedPoints)
                })
                .ToDictionaryAsync(b => b.UserId, ct);

        // ======================================
        // 12. TONG HOP THEO TUNG NHAN VIEN
        // ======================================

        foreach (var employeeId in employeeIds)
        {
            ct.ThrowIfCancellationRequested();

            var attendance =
                attendances.GetValueOrDefault(employeeId);

            var achievement =
                achievements.GetValueOrDefault(employeeId);

            var uncheckedShifts =
                assignmentsByEmployee[employeeId];

            // Tong so ca duoc phan cong
            int assignedShifts =
                (attendance?.CheckedInShifts ?? 0)
                + uncheckedShifts.Count();

            // So ca thieu check-in
            int missingCheckIns = 0;

            foreach (var assignment in uncheckedShifts)
            {
                // Xu ly ca ngay va ca qua dem
                var (_, endShiftUtc) =
                    ShiftScheduleTime.GetScheduledWindow(
                        assignment);

                // Chi tinh thieu check-in khi da het ca
                if (nowUtc >= endShiftUtc)
                {
                    missingCheckIns++;
                }
            }

            // Khong co du lieu trong ky
            if (assignedShifts == 0 &&
                achievement == null)
            {
                continue;
            }

            // Tao ket qua hieu suat
            result[employeeId] =
                new EmployeePerformanceMetrics(
                    AssignedShifts:
                        assignedShifts,

                    CompletedShifts:
                        attendance?.CompletedShifts ?? 0,

                    LateCheckIns:
                        attendance?.LateCheckIns ?? 0,

                    MissingCheckIns:
                        missingCheckIns,

                    MissingCheckOuts:
                        attendance?.MissingCheckOuts ?? 0,

                    TotalWorkingMinutes:
                        attendance?.TotalWorkingMinutes ?? 0L,

                    BadgesEarned:
                        achievement?.BadgesEarned ?? 0,

                    AwardedPoints:
                        achievement?.AwardedPoints ?? 0L
                );
        }

        return result;
    }
}