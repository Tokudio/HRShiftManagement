using HRShiftManagement.Application.DTOs.Notifications;

namespace HRShiftManagement.Application.Interfaces;

public interface INotificationService
{
    Task<NotificationPage> ListAsync(Guid userId, int page, int pageSize, CancellationToken ct);
    Task<int> GetUnreadCountAsync(Guid userId, CancellationToken ct);
    Task<bool> MarkReadAsync(Guid userId, Guid id, CancellationToken ct);
    Task MarkAllReadAsync(Guid userId, CancellationToken ct);
}
