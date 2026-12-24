using System.Data;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftChangeRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class ManagerShiftChangeRequestService(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    NotificationPublisher notifications) : IManagerShiftChangeRequestService
{
    public async Task<ManagerShiftChangeRequestPage> GetRequestsAsync(
        string? status,
        Guid? employeeId,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ArgumentException("Thông số phân trang không hợp lệ.");
        }

        var query = db.ShiftChangeRequests.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status) &&
            !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<ShiftChangeRequestStatus>(status, ignoreCase: true, out var parsedStatus))
            {
                throw new ArgumentException("Trạng thái lọc không hợp lệ.");
            }

            query = query.Where(r => r.Status == parsedStatus);
        }

        if (employeeId.HasValue)
        {
            query = query.Where(r => r.UserId == employeeId.Value);
        }

        var totalCount = await query.CountAsync(ct);

        var rows = await query
            .Include(r => r.User)
            .OrderBy(r =>
                r.Status == ShiftChangeRequestStatus.Pending ? 0 :
                r.Status == ShiftChangeRequestStatus.Approved ? 1 : 2)
            .ThenByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = rows.Select(r => new ManagerShiftChangeRequestItem(
            r.Id,
            r.UserId,
            r.User.FullName,
            r.OriginalShiftAssignmentId,
            r.ShiftAssignmentId,
            r.WorkDate,
            r.ShiftName,
            AsUtc(r.ScheduledStartUtc),
            AsUtc(r.ScheduledEndUtc),
            r.Reason,
            r.Status.ToString(),
            r.RejectionReason,
            r.ReviewedAtUtc.HasValue ? AsUtc(r.ReviewedAtUtc.Value) : null,
            r.ReviewedByUserId,
            AsUtc(r.CreatedAt))).ToList();

        return new ManagerShiftChangeRequestPage(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    public async Task<ShiftChangeDecisionResponse> ApproveAsync(
        Guid requestId,
        Guid managerId,
        ApproveShiftChangeRequest? request,
        CancellationToken ct)
    {
        var isolation = db.Database.IsSqlServer()
            ? IsolationLevel.Serializable
            : IsolationLevel.Serializable;

        await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);
        await EnsureActiveManagerAsync(managerId, ct);

        var changeRequest = await db.ShiftChangeRequests
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy yêu cầu đổi ca.");

        if (changeRequest.Status != ShiftChangeRequestStatus.Pending)
        {
            throw new ShiftChangeRequestConflictException("Yêu cầu đổi ca này đã được xử lý trước đó.");
        }

        if (await db.Attendances.AnyAsync(
            a => a.OriginalShiftAssignmentId == changeRequest.OriginalShiftAssignmentId, ct))
        {
            throw new ShiftChangeRequestConflictException(
                "Ca làm việc này đã phát sinh dữ liệu chấm công, không thể phê duyệt đổi ca.");
        }

        var nowOffset = timeProvider.GetUtcNow();
        var nowUtc = nowOffset.UtcDateTime;

        ShiftAssignment? existingAssignment = changeRequest.ShiftAssignmentId.HasValue
            ? await db.ShiftAssignments
                .Include(a => a.Shift)
                .FirstOrDefaultAsync(a => a.Id == changeRequest.ShiftAssignmentId.Value, ct)
            : null;

        Guid? newAssignmentId = null;
        string? newShiftName = null;
        DateOnly? newWorkDate = null;

        if (request?.NewShiftId is Guid targetShiftId && targetShiftId != Guid.Empty)
        {
            var targetShift = await db.Shifts
                .FirstOrDefaultAsync(s => s.Id == targetShiftId, ct)
                ?? throw new KeyNotFoundException("Không tìm thấy ca làm việc mới được chọn.");

            var targetDate = request.NewWorkDate ?? changeRequest.WorkDate;

            // Kiểm tra nhân viên đã có ca mới này chưa (trừ ca cũ đang đổi)
            bool duplicateAssignment = await db.ShiftAssignments.AnyAsync(a =>
                a.EmployeeId == changeRequest.UserId &&
                a.ShiftId == targetShiftId &&
                a.WorkDate == targetDate &&
                (existingAssignment == null || a.Id != existingAssignment.Id), ct);

            if (duplicateAssignment)
            {
                throw new ShiftChangeRequestConflictException(
                    $"Nhân viên đã được phân công ca {targetShift.Name} ngày {targetDate:dd/MM/yyyy}.");
            }

            // Kiểm tra xung đột khung giờ với các ca khác của nhân viên trong ngày lân cận
            var (newStartUtc, newEndUtc) = GetWindow(targetDate, targetShift);
            var nearbyAssignments = await db.ShiftAssignments
                .AsNoTracking()
                .Include(a => a.Shift)
                .Where(a =>
                    a.EmployeeId == changeRequest.UserId &&
                    a.WorkDate >= targetDate.AddDays(-1) &&
                    a.WorkDate <= targetDate.AddDays(1) &&
                    (existingAssignment == null || a.Id != existingAssignment.Id))
                .ToListAsync(ct);

            foreach (var other in nearbyAssignments)
            {
                var (otherStart, otherEnd) = ShiftScheduleTime.GetScheduledWindow(other);
                if (newStartUtc < otherEnd && newEndUtc > otherStart)
                {
                    throw new ShiftChangeRequestConflictException(
                        $"Ca mới bị trùng khung giờ với ca {other.Shift.Name} ngày {other.WorkDate:dd/MM/yyyy}.");
                }
            }

            // Kiểm tra sức chứa MaxEmployees của ca mới
            int currentCount = await db.ShiftAssignments.CountAsync(a =>
                a.ShiftId == targetShiftId &&
                a.WorkDate == targetDate &&
                (existingAssignment == null || a.Id != existingAssignment.Id), ct);

            if (currentCount >= targetShift.MaxEmployees)
            {
                throw new ShiftChangeRequestConflictException(
                    $"Ca {targetShift.Name} ngày {targetDate:dd/MM/yyyy} đã đủ số lượng nhân viên tối đa.");
            }

            if (existingAssignment is not null)
            {
                db.ShiftAssignments.Remove(existingAssignment);
            }

            var newAssignment = new ShiftAssignment
            {
                Id = Guid.NewGuid(),
                ShiftId = targetShift.Id,
                EmployeeId = changeRequest.UserId,
                WorkDate = targetDate,
                CreatedAt = nowUtc,
                CreatedBy = managerId.ToString()
            };
            db.ShiftAssignments.Add(newAssignment);

            newAssignmentId = newAssignment.Id;
            newShiftName = targetShift.Name;
            newWorkDate = targetDate;

            if (notifications.Enabled)
            {
                notifications.Add(
                    changeRequest.UserId,
                    targetDate,
                    targetShift,
                    NotificationType.ShiftUpdated,
                    "Yêu cầu đổi ca đã được phê duyệt",
                    nowOffset);
            }
        }
        else if (existingAssignment is not null)
        {
            var oldShift = existingAssignment.Shift;
            var oldDate = existingAssignment.WorkDate;
            db.ShiftAssignments.Remove(existingAssignment);

            if (notifications.Enabled)
            {
                notifications.Add(
                    changeRequest.UserId,
                    oldDate,
                    oldShift,
                    NotificationType.ShiftUpdated,
                    "Yêu cầu đổi ca đã được phê duyệt (đã gỡ ca cũ)",
                    nowOffset);
            }
        }

        changeRequest.Approve(managerId, nowUtc);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new ShiftChangeDecisionResponse(
            changeRequest.Id,
            changeRequest.Status.ToString(),
            changeRequest.RejectionReason,
            changeRequest.ReviewedAtUtc.HasValue ? AsUtc(changeRequest.ReviewedAtUtc.Value) : null,
            changeRequest.ReviewedByUserId,
            newAssignmentId,
            newShiftName,
            newWorkDate);
    }

    public async Task<ShiftChangeDecisionResponse> RejectAsync(
        Guid requestId,
        Guid managerId,
        string reason,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await EnsureActiveManagerAsync(managerId, ct);

        var changeRequest = await db.ShiftChangeRequests
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy yêu cầu đổi ca.");

        if (changeRequest.Status != ShiftChangeRequestStatus.Pending)
        {
            throw new ShiftChangeRequestConflictException("Yêu cầu đổi ca này đã được xử lý trước đó.");
        }

        var nowOffset = timeProvider.GetUtcNow();
        var nowUtc = nowOffset.UtcDateTime;

        changeRequest.Reject(managerId, reason, nowUtc);

        if (notifications.Enabled)
        {
            var localStart = ShiftScheduleTime.GetLocalTime(changeRequest.ScheduledStartUtc);
            var localEnd = ShiftScheduleTime.GetLocalTime(changeRequest.ScheduledEndUtc);
            db.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                UserId = changeRequest.UserId,
                Title = "Yêu cầu đổi ca bị từ chối",
                Message = $"Yêu cầu đổi ca {changeRequest.ShiftName} ngày {changeRequest.WorkDate:dd/MM/yyyy} bị từ chối. Lý do: {changeRequest.RejectionReason}",
                Type = NotificationType.ShiftUpdated,
                ShiftName = changeRequest.ShiftName,
                WorkDate = changeRequest.WorkDate,
                StartTime = TimeOnly.FromDateTime(localStart),
                EndTime = TimeOnly.FromDateTime(localEnd),
                CreatedAt = nowUtc
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new ShiftChangeDecisionResponse(
            changeRequest.Id,
            changeRequest.Status.ToString(),
            changeRequest.RejectionReason,
            changeRequest.ReviewedAtUtc.HasValue ? AsUtc(changeRequest.ReviewedAtUtc.Value) : null,
            changeRequest.ReviewedByUserId,
            null,
            null,
            null);
    }

    private async Task EnsureActiveManagerAsync(Guid managerId, CancellationToken ct)
    {
        bool valid = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == managerId &&
            u.Role == UserRole.Manager &&
            u.Status == UserStatus.Active, ct);

        if (!valid)
        {
            throw new UnauthorizedAccessException("Tài khoản quản lý không hợp lệ hoặc đã bị khóa.");
        }
    }

    private static (DateTime StartUtc, DateTime EndUtc) GetWindow(DateOnly workDate, Shift shift)
    {
        var endDate = shift.EndTime < shift.StartTime ? workDate.AddDays(1) : workDate;
        return (
            ShiftScheduleTime.GetUtc(workDate, shift.StartTime),
            ShiftScheduleTime.GetUtc(endDate, shift.EndTime));
    }

    private static DateTimeOffset AsUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
