namespace HRShiftManagement.Application.DTOs.Attendance;

/// <summary>
/// ShiftAssignmentId là mã phân công gốc, vẫn dùng được sau khi gỡ phân công.
/// </summary>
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
    string Status);

public sealed record EligibleAttendanceShift(
    Guid ShiftAssignmentId,
    DateOnly WorkDate,
    string ShiftName,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc);

public sealed record CurrentAttendanceResponse(
    AttendanceResponse? OpenAttendance,
    IReadOnlyList<EligibleAttendanceShift> EligibleShifts,
    AttendanceResponse? LastCheckedOutAttendance);

public sealed record AttendanceHistoryResponse(
    IReadOnlyList<AttendanceResponse> Items,
    int Page,
    bool HasMore);
