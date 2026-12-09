namespace HRShiftManagement.Application.DTOs.Attendance;

public sealed record AttendanceResponse(
    Guid Id,
    Guid ShiftAssignmentId,
    DateOnly WorkDate,
    string ShiftName,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    DateTimeOffset CheckedInAtUtc,
    DateTimeOffset? CheckedOutAtUtc,
    int? ActualWorkingMinutes,
    string Status)
{
    public bool IsLate => AttendancePunctuality.IsLate(CheckedInAtUtc, ScheduledStartUtc);
}

internal static class AttendancePunctuality
{
    // Dùng timestamp thực tế và snapshot, giữ độ chính xác dưới một giây.
    internal static bool IsLate(DateTimeOffset checkedInAtUtc, DateTimeOffset scheduledStartUtc) =>
        checkedInAtUtc > scheduledStartUtc;
}

public sealed record EligibleAttendanceShift(
    Guid ShiftAssignmentId,
    DateOnly WorkDate,
    string ShiftName,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc);

public sealed record CurrentAttendanceResponse(
    AttendanceResponse? OpenAttendance,
    IReadOnlyList<EligibleAttendanceShift> EligibleShifts,
    AttendanceResponse? LastCheckedOutAttendance,
    string? CheckInNotice = null,
    DateTimeOffset? ServerTimeUtc = null,
    DateTimeOffset? NextCheckInTransitionUtc = null);

public sealed record AttendanceHistoryResponse(
    IReadOnlyList<AttendanceResponse> Items,
    int Page,
    bool HasMore);
