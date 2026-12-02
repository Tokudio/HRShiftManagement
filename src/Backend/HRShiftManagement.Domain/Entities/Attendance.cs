using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

public sealed class Attendance : BaseEntity
{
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
        CreatedAt = checkedInAtUtc;
        CreatedBy = UserId.ToString();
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
    public DateTime CheckedInAtUtc { get; private set; }
    public DateTime? CheckedOutAtUtc { get; private set; }
    public int? ActualWorkingMinutes { get; private set; }
}
