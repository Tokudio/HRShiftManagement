using HRShiftManagement.Domain.Common;
using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Domain.Entities;

public sealed class Attendance : BaseEntity
{
    public const int AdjustmentReasonMaxLength = 1000;

    private Attendance() { }

    public Attendance(
        ShiftAssignment assignment,
        DateTime scheduledStartUtc,
        DateTime scheduledEndUtc,
        DateTime checkedInAtUtc)
    {
        Id = Guid.NewGuid();
        UserId = assignment.EmployeeId;
        OriginalShiftAssignmentId = assignment.Id;
        ShiftAssignmentId = assignment.Id;
        WorkDate = assignment.WorkDate;
        ShiftName = assignment.Shift.Name;
        ScheduledStartUtc = scheduledStartUtc;
        ScheduledEndUtc = scheduledEndUtc;
        CheckedInAtUtc = checkedInAtUtc;
        AdjustmentStatus = AttendanceAdjustmentStatus.None;
        IsPaidLeave = false;
        CreatedAt = checkedInAtUtc;
        CreatedBy = UserId.ToString();
    }

    public static Attendance CreateForAdjustment(
        ShiftAssignment assignment,
        DateTime scheduledStartUtc,
        DateTime scheduledEndUtc,
        Guid managerId,
        DateTime nowUtc)
    {
        return new Attendance
        {
            Id = Guid.NewGuid(),
            UserId = assignment.EmployeeId,
            OriginalShiftAssignmentId = assignment.Id,
            ShiftAssignmentId = assignment.Id,
            WorkDate = assignment.WorkDate,
            ShiftName = assignment.Shift.Name,
            ScheduledStartUtc = scheduledStartUtc,
            ScheduledEndUtc = scheduledEndUtc,
            AdjustmentStatus = AttendanceAdjustmentStatus.None,
            IsPaidLeave = false,
            CreatedAt = nowUtc,
            CreatedBy = managerId.ToString()
        };
    }

    public Guid UserId { get; private set; }
    public User User { get; private set; } = null!;

    /// <summary>
    /// Giữ mã phân công gốc kể cả khi phân công đã bị gỡ khỏi lịch.
    /// </summary>
    public Guid OriginalShiftAssignmentId { get; private set; }
    public Guid? ShiftAssignmentId { get; private set; }
    public ShiftAssignment? ShiftAssignment { get; private set; }

    public DateOnly WorkDate { get; private set; }
    public string ShiftName { get; private set; } = string.Empty;
    public DateTime ScheduledStartUtc { get; private set; }
    public DateTime ScheduledEndUtc { get; private set; }
    public DateTime? CheckedInAtUtc { get; private set; }
    public DateTime? CheckedOutAtUtc { get; private set; }
    public int? ActualWorkingMinutes { get; private set; }

    public AttendanceAdjustmentStatus AdjustmentStatus { get; private set; } = AttendanceAdjustmentStatus.None;
    public bool IsPaidLeave { get; private set; }
    public string? AdjustmentReason { get; private set; }
    public Guid? AdjustedByUserId { get; private set; }
    public DateTime? AdjustedAtUtc { get; private set; }

    public void ApplyManualAdjustment(
        DateTime checkInUtc,
        DateTime checkOutUtc,
        string reason,
        Guid managerId,
        DateTime nowUtc)
    {
        if (checkOutUtc <= checkInUtc)
        {
            throw new ArgumentException("Giờ ra phải lớn hơn giờ vào.");
        }

        var duration = checkOutUtc - checkInUtc;
        if (duration.TotalHours > 24)
        {
            throw new ArgumentException("Thời gian làm việc trong một ca không được vượt quá 24 giờ.");
        }

        var trimmedReason = ValidateReason(reason);

        CheckedInAtUtc = checkInUtc;
        CheckedOutAtUtc = checkOutUtc;
        ActualWorkingMinutes = (int)(duration.Ticks / TimeSpan.TicksPerMinute);
        AdjustmentStatus = AttendanceAdjustmentStatus.ManualAdjusted;
        IsPaidLeave = false;
        AdjustmentReason = trimmedReason;
        AdjustedByUserId = managerId;
        AdjustedAtUtc = nowUtc;
        UpdatedAt = nowUtc;
        UpdatedBy = managerId.ToString();
    }

    public void ApplyStatusAdjustment(
        AttendanceAdjustmentStatus status,
        bool isPaidLeave,
        string reason,
        Guid managerId,
        DateTime nowUtc)
    {
        if (status is not (AttendanceAdjustmentStatus.ExcusedAbsence
            or AttendanceAdjustmentStatus.UnexcusedAbsence
            or AttendanceAdjustmentStatus.Cancelled))
        {
            throw new ArgumentException("Trạng thái điều chỉnh chấm công không hợp lệ.", nameof(status));
        }

        var trimmedReason = ValidateReason(reason);

        CheckedInAtUtc = null;
        CheckedOutAtUtc = null;
        ActualWorkingMinutes = null;
        AdjustmentStatus = status;
        IsPaidLeave = status == AttendanceAdjustmentStatus.ExcusedAbsence && isPaidLeave;
        AdjustmentReason = trimmedReason;
        AdjustedByUserId = managerId;
        AdjustedAtUtc = nowUtc;
        UpdatedAt = nowUtc;
        UpdatedBy = managerId.ToString();
    }

    private static string ValidateReason(string? reason)
    {
        var trimmed = reason?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Vui lòng nhập lý do điều chỉnh chấm công.");
        }

        if (trimmed.Length > AdjustmentReasonMaxLength)
        {
            throw new ArgumentException($"Lý do điều chỉnh không được vượt quá {AdjustmentReasonMaxLength} ký tự.");
        }

        return trimmed;
    }
}
