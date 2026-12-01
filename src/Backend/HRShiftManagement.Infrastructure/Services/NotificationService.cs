using HRShiftManagement.Application.DTOs.Notifications;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class NotificationService(ApplicationDbContext db, TimeProvider timeProvider) : INotificationService
{
    public async Task<NotificationPage> ListAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var items = await ForUser(userId)
            .AsNoTracking()
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .Select(notification => new NotificationResponse(
                notification.Id,
                notification.Title,
                notification.Message,
                notification.Type.ToString(),
                notification.ShiftName,
                notification.WorkDate,
                notification.StartTime,
                notification.EndTime,
                notification.IsRead,
                DateTime.SpecifyKind(notification.CreatedAt, DateTimeKind.Utc),
                notification.ReadAt == null
                    ? null
                    : DateTime.SpecifyKind(notification.ReadAt.Value, DateTimeKind.Utc)))
            .ToListAsync(ct);

        var hasMore = items.Count > pageSize;
        if (hasMore)
            items.RemoveAt(pageSize);

        return new NotificationPage(items, page, hasMore);
    }

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken ct) =>
        ForUser(userId).CountAsync(notification => !notification.IsRead, ct);

    public async Task<bool> MarkReadAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var notification = ForUser(userId).Where(item => item.Id == id);
        var updated = await MarkAsReadAsync(notification, ct);
        return updated > 0 || await notification.AnyAsync(ct);
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken ct) =>
        await MarkAsReadAsync(ForUser(userId), ct);

    private IQueryable<Notification> ForUser(Guid userId) =>
        db.Notifications.Where(notification => notification.UserId == userId);

    private Task<int> MarkAsReadAsync(IQueryable<Notification> query, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return query.Where(notification => !notification.IsRead)
            .ExecuteUpdateAsync(update => update
                .SetProperty(notification => notification.IsRead, true)
                .SetProperty(notification => notification.ReadAt, now), ct);
    }
}
