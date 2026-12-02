using HRShiftManagement.Domain.Entities;

namespace HRShiftManagement.Infrastructure.Services;

internal static class ShiftScheduleTime
{
    private static readonly TimeZoneInfo ScheduleTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    internal static DateOnly GetLocalDate(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, ScheduleTimeZone).DateTime);

    internal static (DateTime StartUtc, DateTime EndUtc) GetScheduledWindow(ShiftAssignment assignment)
    {
        var shift = assignment.Shift;
        var endDate = shift.EndTime < shift.StartTime ? assignment.WorkDate.AddDays(1) : assignment.WorkDate;
        return (
            TimeZoneInfo.ConvertTimeToUtc(assignment.WorkDate.ToDateTime(shift.StartTime), ScheduleTimeZone),
            TimeZoneInfo.ConvertTimeToUtc(endDate.ToDateTime(shift.EndTime), ScheduleTimeZone));
    }
}
