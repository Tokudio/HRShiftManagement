using HRShiftManagement.Domain.Entities;

namespace HRShiftManagement.Infrastructure.Services;

internal static class ShiftScheduleTime
{
    private static readonly TimeZoneInfo ScheduleTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    internal static DateOnly GetLocalDate(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, ScheduleTimeZone).DateTime);

    internal static DateTime GetUtc(DateOnly date, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), ScheduleTimeZone);

    internal static DateTime GetLocalTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, ScheduleTimeZone);

    internal static (DateTime StartUtc, DateTime EndUtc) GetScheduledWindow(ShiftAssignment assignment)
    {
        var shift = assignment.Shift;
        var endDate = shift.EndTime < shift.StartTime ? assignment.WorkDate.AddDays(1) : assignment.WorkDate;
        return (
            GetUtc(assignment.WorkDate, shift.StartTime),
            GetUtc(endDate, shift.EndTime));
    }
}
