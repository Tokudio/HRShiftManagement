using System.Data;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftChangeRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class ShiftChangeRequestService(ApplicationDbContext db, TimeProvider timeProvider) : IShiftChangeRequestService
{
    public async Task<ShiftChangeRequestResponse> CreateAsync(Guid userId, CreateShiftChangeRequest request, CancellationToken ct)
    {
        if (request.ShiftAssignmentId is not Guid assignmentId || assignmentId == Guid.Empty)
            throw new ArgumentException("Mã phân công không hợp lệ.");

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > ShiftChangeRequest.ReasonMaxLength)
            throw new ArgumentException($"Lý do đổi ca phải có từ 1 đến {ShiftChangeRequest.ReasonMaxLength} ký tự sau khi trim.");

        try
        {
            // Serializable giữ ổn định phân công, mẫu ca và cả khoảng trống Attendance đến khi commit.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await EnsureActiveEmployeeAsync(userId, ct);

            var assignment = await db.ShiftAssignments.AsNoTracking().Include(item => item.Shift)
                .SingleOrDefaultAsync(item => item.Id == assignmentId && item.EmployeeId == userId, ct)
                ?? throw new KeyNotFoundException("Không tìm thấy phân công.");

            var (startUtc, endUtc) = ShiftScheduleTime.GetScheduledWindow(assignment);
            if (await db.Attendances.AnyAsync(item => item.OriginalShiftAssignmentId == assignmentId, ct))
                throw new ShiftChangeRequestConflictException("Phân công này đã có dữ liệu chấm công.");

            if (await db.ShiftChangeRequests.AnyAsync(item => item.OriginalShiftAssignmentId == assignmentId &&
                (item.Status == ShiftChangeRequestStatus.Pending || item.Status == ShiftChangeRequestStatus.Approved), ct))
                throw DuplicateRequest();

            // Đọc đồng hồ sau các truy vấn có thể phải chờ khóa, kể cả khi ca vừa bắt đầu trong lúc chờ.
            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (now >= startUtc)
                throw new ShiftChangeRequestConflictException("Chỉ có thể gửi yêu cầu đổi ca trước khi ca bắt đầu.");

            var changeRequest = new ShiftChangeRequest(assignment, startUtc, endUtc, reason, now);
            db.ShiftChangeRequests.Add(changeRequest);
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            finally
            {
                db.Entry(changeRequest).State = EntityState.Detached;
            }

            return ToResponse(changeRequest);
        }
        catch (DbUpdateException ex) when (!ct.IsCancellationRequested &&
            ex.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>().Any(error =>
                error.Number is 2601 or 2627 &&
                error.Message.Contains($"'{ShiftChangeRequestConfiguration.ActiveAssignmentIndex}'", StringComparison.Ordinal)))
        {
            throw DuplicateRequest();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex.GetBaseException() is SqlException { Number: 1205 or 1222 })
        {
            // Sau khi thoát transaction, trả lỗi tạm thời để client kiểm tra lại lịch sử.
            throw new ShiftChangeRequestTemporarilyUnavailableException(ex);
        }
    }

    public async Task<ShiftChangeRequestPage> GetMyRequestsAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > ShiftChangeRequestPage.MaxPage || pageSize is < 1 or > ShiftChangeRequestPage.MaxPageSize)
            throw new ArgumentException("Thông số phân trang không hợp lệ.");

        await EnsureActiveEmployeeAsync(userId, ct);

        var items = await db.ShiftChangeRequests.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = items.Count > pageSize;
        if (hasMore)
            items.RemoveAt(pageSize);

        return new ShiftChangeRequestPage(items.Select(ToResponse).ToList(), page, hasMore);
    }

    private async Task EnsureActiveEmployeeAsync(Guid userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(user =>
                user.Id == userId && user.Role == UserRole.Employee && user.Status == UserStatus.Active, ct))
            throw new UnauthorizedAccessException();
    }

    private static ShiftChangeRequestConflictException DuplicateRequest() =>
        new("Phân công này đã có yêu cầu đổi ca đang chờ duyệt hoặc đã được duyệt.");

    // datetime2 không lưu DateTimeKind. Gắn lại UTC khi tạo response để JSON luôn có hậu tố Z.
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static ShiftChangeRequestResponse ToResponse(ShiftChangeRequest item) => new(
        item.Id,
        item.OriginalShiftAssignmentId,
        item.ShiftAssignmentId,
        item.WorkDate,
        item.ShiftName,
        AsUtc(item.ScheduledStartUtc),
        AsUtc(item.ScheduledEndUtc),
        item.Reason,
        item.Status.ToString(),
        AsUtc(item.CreatedAt),
        item.UpdatedAt is DateTime updatedAt ? AsUtc(updatedAt) : null,
        item.RejectionReason,
        item.ReviewedAtUtc is DateTime reviewedAt ? AsUtc(reviewedAt) : null,
        item.ReviewedByUserId);
}
