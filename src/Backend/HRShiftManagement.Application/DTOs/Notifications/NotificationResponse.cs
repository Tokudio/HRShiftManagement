namespace HRShiftManagement.Application.DTOs.Notifications;

public sealed record NotificationResponse(
    Guid Id,
    string Title,
    string Message,
    string Type,
    string ShiftName,
    DateOnly WorkDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    bool IsRead,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

public sealed record NotificationPage(
    IReadOnlyList<NotificationResponse> Items,
    int Page,
    bool HasMore);

public sealed record UnreadNotificationCount(int Count);
