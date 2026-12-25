using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Domain.Entities;

namespace HRShiftManagement.Application.DTOs.Attendance;

public sealed record ManualAttendanceAdjustRequest(
    DateTimeOffset CheckInAtUtc,
    DateTimeOffset CheckOutAtUtc,
    [Required(ErrorMessage = "Vui lòng nhập lý do chấm công bù.")]
    [StringLength(HRShiftManagement.Domain.Entities.Attendance.AdjustmentReasonMaxLength)]
    string Reason);

public sealed record ExcusedAbsenceRequest(
    bool IsPaidLeave,
    [Required(ErrorMessage = "Vui lòng nhập lý do vắng có phép.")]
    [StringLength(HRShiftManagement.Domain.Entities.Attendance.AdjustmentReasonMaxLength)]
    string Reason);

public sealed record AttendanceReasonRequest(
    [Required(ErrorMessage = "Vui lòng nhập lý do điều chỉnh.")]
    [StringLength(HRShiftManagement.Domain.Entities.Attendance.AdjustmentReasonMaxLength)]
    string Reason);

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
    string Status,
    Guid? AttendanceId = null,
    bool IsPaidLeave = false,
    string? AdjustmentReason = null,
    string? AdjustedByName = null,
    DateTimeOffset? AdjustedAtUtc = null,
    bool IsPayrollLocked = false
)
{
    public bool? IsLate => CheckedInAtUtc is { } checkedIn
        ? AttendancePunctuality.IsLate(checkedIn, ScheduledStartUtc)
        : null;

    public int? LateMinutes => CheckedInAtUtc is { } checkedIn
        ? (checkedIn > ScheduledStartUtc ? (int)((checkedIn - ScheduledStartUtc).Ticks / TimeSpan.TicksPerMinute) : 0)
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
