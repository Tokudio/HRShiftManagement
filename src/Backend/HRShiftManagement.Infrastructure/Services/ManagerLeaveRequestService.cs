using System.Data;
using HRShiftManagement.Application.DTOs.LeaveRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

// US 4.2 - Duyet hoac tu choi don nghi phep
public sealed class ManagerLeaveRequestService(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    ILeaveRequestLock requestLock)
    : IManagerLeaveRequestService
{
    // ==========================================
    // 1. LAY DANH SACH DON NGHI PHEP
    // US 4.2 - Duyet don nghi phep
    // US 6.3 - Bao cao cham cong va nghi phep
    // ==========================================

    public async Task<ManagerLeaveRequestPage> GetAllAsync(
        int page,
        int pageSize,
        CancellationToken ct,
        Guid? employeeId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null)
    {
        // Kiem tra phan trang
        if (page < 1 || page > 1000000 ||
            pageSize < 1 || pageSize > 100)
        {
            throw new ArgumentException(
                "Thông số phân trang không hợp lệ.");
        }

        // Kiem tra khoang thoi gian
        if (fromDate.HasValue &&
            toDate.HasValue &&
            fromDate.Value > toDate.Value)
        {
            throw new ArgumentException(
                "Ngày bắt đầu không được lớn hơn ngày kết thúc.");
        }

        // Kiem tra gioi han ngay
        if (fromDate == DateOnly.MinValue ||
            toDate == DateOnly.MaxValue)
        {
            throw new ArgumentException(
                "Khoảng thời gian không hợp lệ.");
        }

        // Dong bo gioi han voi bao cao cham cong
        if (fromDate.HasValue &&
            toDate.HasValue &&
            toDate.Value.DayNumber -
            fromDate.Value.DayNumber > 365)
        {
            throw new ArgumentException(
                "Vui lòng chọn khoảng thời gian tối đa 366 ngày.");
        }

        // Lay tat ca don nghi phep
        var query = db.LeaveRequests
            .AsNoTracking();

        // ======================================
        // LOC THEO NHAN VIEN
        // ======================================

        if (employeeId.HasValue)
        {
            query = query.Where(r =>
                r.UserId == employeeId.Value);
        }

        // ======================================
        // LOC THEO NGAY BAT DAU
        // ======================================

        if (fromDate.HasValue)
        {
            var startUtc = ShiftScheduleTime.GetUtc(
                fromDate.Value,
                TimeOnly.MinValue);

            query = query.Where(r =>
                r.EndTimeUtc > startUtc);
        }

        // ======================================
        // LOC THEO NGAY KET THUC
        // ======================================

        if (toDate.HasValue)
        {
            var endUtc = ShiftScheduleTime.GetUtc(
                toDate.Value.AddDays(1),
                TimeOnly.MinValue);

            query = query.Where(r =>
                r.StartTimeUtc < endUtc);
        }

        // ======================================
        // DEM TONG SO DON SAU KHI LOC
        // ======================================

        var totalCount = await query.CountAsync(ct);

        // ======================================
        // SAP XEP VA PHAN TRANG
        // ======================================

        var requests = await query
            .Include(r => r.User)
            .OrderBy(r =>
                r.Status == LeaveRequestStatus.Pending ? 0 :
                r.Status == LeaveRequestStatus.Approved ? 1 : 2)
            .ThenByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        // Chuyen thanh DTO
        var items = requests
            .Select(ToItem)
            .ToList();

        // Tra ve ket qua
        return new ManagerLeaveRequestPage(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    // ==========================================
    // 2. LAY DANH SACH DON CHO DUYET
    // ==========================================

    public async Task<ManagerLeaveRequestPage> GetPendingAsync(
        int page,
        int pageSize,
        CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ArgumentException(
                "Thong so phan trang khong hop le.");
        }

        var query = db.LeaveRequests
            .AsNoTracking()
            .Where(r => r.Status == LeaveRequestStatus.Pending);

        var totalCount = await query.CountAsync(ct);

        var requests = await query
            .Include(r => r.User)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = requests
            .Select(ToItem)
            .ToList();

        return new ManagerLeaveRequestPage(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    // ==========================================
    // 3. PHE DUYET DON NGHI PHEP
    // ==========================================

    public Task<LeaveDecisionResponse> ApproveAsync(
        Guid requestId,
        Guid managerId,
        CancellationToken ct)
    {
        return ProcessDecisionAsync(
            requestId,
            managerId,
            approve: true,
            rejectionReason: null,
            ct);
    }

    // ==========================================
    // 4. TU CHOI DON NGHI PHEP
    // ==========================================

    public Task<LeaveDecisionResponse> RejectAsync(
        Guid requestId,
        Guid managerId,
        string reason,
        CancellationToken ct)
    {
        return ProcessDecisionAsync(
            requestId,
            managerId,
            approve: false,
            rejectionReason: reason,
            ct);
    }

    // ==========================================
    // 5. XU LY QUYET DINH CUA MANAGER
    // ==========================================

    private async Task<LeaveDecisionResponse> ProcessDecisionAsync(
        Guid requestId,
        Guid managerId,
        bool approve,
        string? rejectionReason,
        CancellationToken ct)
    {
        if (requestId == Guid.Empty || managerId == Guid.Empty)
        {
            throw new ArgumentException(
                "Ma don hoac ma Manager khong hop le.");
        }

        // Bat buoc co ly do khi tu choi.
        if (!approve)
        {
            rejectionReason = rejectionReason?.Trim();

            if (string.IsNullOrWhiteSpace(rejectionReason))
            {
                throw new ArgumentException(
                    "Vui long nhap ly do tu choi.");
            }

            if (rejectionReason.Length > LeaveRequest.ReasonMaxLength)
            {
                throw new ArgumentException(
                    "Ly do tu choi khong duoc qua 1000 ky tu.");
            }
        }

        // Tim nhan vien so huu don de lay khoa xu ly.
        var employeeId = await db.LeaveRequests
            .AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => (Guid?)r.UserId)
            .SingleOrDefaultAsync(ct);

        if (employeeId is null)
        {
            throw new KeyNotFoundException(
                "Khong tim thay don nghi phep.");
        }

        // Duyet don va go ca trong cung mot transaction.
        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        // Khoa theo nhan vien hien co cua US 4.1.
        if (db.Database.IsSqlServer())
        {
            await requestLock.AcquireAsync(
                employeeId.Value, ct);
        }

        // Kiem tra tai khoan Manager dang hoat dong.
        var validManager = await db.Users
            .AsNoTracking()
            .AnyAsync(u =>
                u.Id == managerId &&
                u.Role == UserRole.Manager &&
                u.Status == UserStatus.Active,
                ct);

        if (!validManager)
        {
            throw new UnauthorizedAccessException(
                "Tai khoan khong co quyen duyet don.");
        }

        // Doc lai don sau khi da lay khoa.
        var request = await db.LeaveRequests
            .Include(r => r.User)
            .SingleOrDefaultAsync(r => r.Id == requestId, ct);

        if (request is null)
        {
            throw new KeyNotFoundException(
                "Khong tim thay don nghi phep.");
        }

        if (request.Status != LeaveRequestStatus.Pending)
        {
            throw new InvalidOperationException(
                "Don nghi phep da duoc xu ly truoc do.");
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var removedCount = 0;

        if (approve)
        {
            // Tim cac ca trung thoi gian nghi.
            var assignments = await GetOverlappingAssignmentsAsync(
                request, ct);

            // Chi go phan cong ca, KHONG xoa don nghi phep.
            if (assignments.Count > 0)
            {
                db.ShiftAssignments.RemoveRange(assignments);
                removedCount = assignments.Count;
            }

            // Chuyen trang thai Pending -> Approved.
            request.Approve(managerId, nowUtc);
        }
        else
        {
            // Chuyen Pending -> Rejected.
            // Khong go bat ky phan cong ca nao.
            request.Reject(
                managerId,
                rejectionReason!,
                nowUtc);
        }

        // Luu thay doi vao database.
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);

        return new LeaveDecisionResponse(
            ToItem(request),
            removedCount);
    }

    // ==========================================
    // 6. TIM CAC CA TRUNG THOI GIAN NGHI
    // ==========================================

    private async Task<List<ShiftAssignment>>
        GetOverlappingAssignmentsAsync(
            LeaveRequest request,
            CancellationToken ct)
    {
        // Thoi gian nghi phep theo UTC.
        var leaveStart = AsUtc(request.StartTimeUtc);
        var leaveEnd = AsUtc(request.EndTimeUtc);

        // Chuyen sang ngay Viet Nam.
        var startDay = ShiftScheduleTime.GetLocalDate(
            new DateTimeOffset(leaveStart));

        var endDay = ShiftScheduleTime.GetLocalDate(
            new DateTimeOffset(leaveEnd));

        // Lay them ngay truoc de xu ly ca qua dem.
        var fromDate = startDay.AddDays(-1);

        // Tim phan cong co kha nang trung gio.
        var candidates = await db.ShiftAssignments
            .Include(a => a.Shift)
            .Where(a =>
                a.EmployeeId == request.UserId &&
                a.WorkDate >= fromDate &&
                a.WorkDate <= endDay)
            .ToListAsync(ct);

        var overlapping = new List<ShiftAssignment>();

        foreach (var assignment in candidates)
        {
            var (shiftStartUtc, shiftEndUtc) =
                ShiftScheduleTime.GetScheduledWindow(
                    assignment);

            // Hai khoang thoi gian giao nhau.
            if (shiftStartUtc < leaveEnd &&
                shiftEndUtc > leaveStart)
            {
                overlapping.Add(assignment);
            }
        }

        return overlapping;
    }

    // ==========================================
    // 7. CHUYEN ENTITY SANG DTO
    // ==========================================

    private static ManagerLeaveRequestItem ToItem(
        LeaveRequest request)
    {
        return new ManagerLeaveRequestItem(
            request.Id,
            request.UserId,
            request.User.FullName,
            request.Reason,
            AsUtc(request.StartTimeUtc),
            AsUtc(request.EndTimeUtc),
            request.Status.ToString(),
            request.RejectionReason,
            AsUtc(request.CreatedAt),
            request.ReviewedAtUtc is DateTime reviewedAt
                ? AsUtc(reviewedAt)
                : null);
    }

    // ==========================================
    // 8. CHUYEN DATETIME SANG UTC
    // ==========================================

    private static DateTime AsUtc(DateTime value)
    {
        return DateTime.SpecifyKind(
            value,
            DateTimeKind.Utc);
    }
}
