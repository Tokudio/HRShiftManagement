using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.LeaveRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed partial class LeaveRequestService(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    ILeaveRequestLock requestLock) : ILeaveRequestService
{
    public async Task<LeaveRequestResponse> CreateAsync(Guid userId, CreateLeaveRequest request, CancellationToken ct)
    {
        var startUtc = ParseUtc(request.StartTime, "bắt đầu");
        var endUtc = ParseUtc(request.EndTime, "kết thúc");
        if (endUtc <= startUtc)
            throw new ArgumentException("Thời gian kết thúc phải lớn hơn thời gian bắt đầu.");

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > LeaveRequest.ReasonMaxLength)
            throw new ArgumentException($"Lý do nghỉ phải có từ 1 đến {LeaveRequest.ReasonMaxLength} ký tự sau khi trim.");

        try
        {
            // SQL Server giữ ổn định trạng thái tài khoản đã đọc đến lúc commit.
            // Khóa theo Employee tuần tự hóa việc kiểm tra overlap và insert.
            var isolation = db.Database.IsSqlServer() ? IsolationLevel.RepeatableRead : IsolationLevel.Serializable;
            await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);
            await requestLock.AcquireAsync(userId, ct);

            if (!await db.Users.AnyAsync(user =>
                    user.Id == userId && user.Role == UserRole.Employee && user.Status == UserStatus.Active, ct))
                throw new UnauthorizedAccessException();

            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (startUtc < now)
                throw new ArgumentException("Thời gian bắt đầu nghỉ không được ở trong quá khứ.");

            var overlaps = await ForUser(userId).AnyAsync(item =>
                (item.Status == LeaveRequestStatus.Pending || item.Status == LeaveRequestStatus.Approved) &&
                item.StartTimeUtc < endUtc && item.EndTimeUtc > startUtc, ct);
            if (overlaps)
                throw new LeaveRequestOverlapException();

            var leaveRequest = new LeaveRequest(userId, startUtc, endUtc, reason, now);
            db.LeaveRequests.Add(leaveRequest);
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            finally
            {
                db.Entry(leaveRequest).State = EntityState.Detached;
            }

            return ToResponse(leaveRequest);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex.GetBaseException() is SqlException { Number: 1205 })
        {
            throw new LeaveRequestTemporarilyUnavailableException("Yêu cầu nghỉ phép gặp deadlock trên SQL Server.");
        }
    }

    public async Task<LeaveRequestPage> GetMyRequestsAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > LeaveRequestPage.MaxPage || pageSize is < 1 or > LeaveRequestPage.MaxPageSize)
            throw new ArgumentException("Thông số phân trang không hợp lệ.");

        var items = await ForUser(userId)
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = items.Count > pageSize;
        if (hasMore)
            items.RemoveAt(pageSize);

        return new LeaveRequestPage(items.Select(ToResponse).ToList(), page, hasMore);
    }

    private IQueryable<LeaveRequest> ForUser(Guid userId) =>
        db.LeaveRequests.AsNoTracking().Where(item => item.UserId == userId);

    private static DateTime ParseUtc(string? value, string field)
    {
        if (value is null || !IsoTimestamp().IsMatch(value) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp) ||
            timestamp.UtcDateTime == DateTime.MinValue)
        {
            throw new ArgumentException($"Thời gian {field} phải là ISO 8601 hợp lệ, có Z hoặc offset ±HH:mm.");
        }

        return timestamp.UtcDateTime;
    }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\.[0-9]{1,7})?)?(?:Z|[+-][0-9]{2}:[0-9]{2})\z")]
    private static partial Regex IsoTimestamp();

    // SQL Server không lưu DateTimeKind trong datetime2. Gắn lại UTC để JSON có hậu tố Z.
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static LeaveRequestResponse ToResponse(LeaveRequest item) => new(
        item.Id,
        AsUtc(item.StartTimeUtc),
        AsUtc(item.EndTimeUtc),
        item.Reason,
        item.Status.ToString(),
        AsUtc(item.CreatedAt),
        item.UpdatedAt is DateTime updatedAt ? AsUtc(updatedAt) : null);
}
