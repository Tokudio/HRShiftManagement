namespace HRShiftManagement.Application.DTOs.Attendance;

// Thong tin cham cong cua tung nhan vien
public sealed record ManagerAttendanceRow(
    Guid ShiftAssignmentId,
    Guid EmployeeId,
    string EmployeeName,
    DateOnly WorkDate,
    string ShiftName,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    DateTimeOffset? CheckedInAtUtc,
    DateTimeOffset? CheckedOutAtUtc,
    string Status
)
{
    public bool? IsLate => CheckedInAtUtc is { } checkedIn
        ? AttendancePunctuality.IsLate(checkedIn, ScheduledStartUtc)
        : null;
}

// Ket qua danh sach cham cong co phan trang
public sealed record ManagerAttendanceResponse(
    IReadOnlyList<ManagerAttendanceRow> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasMore
);

// Danh sach nhan vien cho bo loc
public sealed record AttendanceEmployeeOption(
    Guid Id,
    string FullName
);
