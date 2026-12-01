using System.Globalization;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Extensions.Options;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class NotificationPublisher(
    ApplicationDbContext db,
    IOptions<NotificationOptions> options,
    TimeProvider timeProvider)
{
    internal bool Enabled => options.Value.Enabled;
    internal DateTimeOffset UtcNow => timeProvider.GetUtcNow();

    internal DateTimeOffset GetLocalTime(DateTimeOffset utcNow) =>
        TimeZoneInfo.ConvertTime(utcNow, TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZoneId));

    internal static bool HasNotEnded(DateOnly workDate, TimeOnly startTime, TimeOnly endTime, DateTimeOffset localNow)
    {
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var time = TimeOnly.FromDateTime(localNow.DateTime);
        var overnight = endTime < startTime;

        return workDate > today
            || (workDate == today && (overnight || endTime > time))
            || (workDate.DayNumber == today.DayNumber - 1 && overnight && endTime > time);
    }

    internal void Add(Guid userId, DateOnly workDate, Shift shift, NotificationType type, string title, DateTimeOffset utcNow)
    {
        var endDay = shift.EndTime < shift.StartTime ? " (ngày hôm sau)" : "";
        var schedule = string.Create(
            CultureInfo.InvariantCulture,
            $"Ca {shift.Name} ngày {workDate:dd/MM/yyyy}, từ {shift.StartTime:HH:mm:ss} đến {shift.EndTime:HH:mm:ss}{endDay}.");

        // Service phân ca lưu thông báo cùng thay đổi nghiệp vụ trong transaction hiện tại.
        db.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = title,
            Message = schedule,
            Type = type,
            ShiftName = shift.Name,
            WorkDate = workDate,
            StartTime = shift.StartTime,
            EndTime = shift.EndTime,
            CreatedAt = utcNow.UtcDateTime
        });
    }
}
