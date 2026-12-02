using HRShiftManagement.Domain.Common;
using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Domain.Entities;

public sealed class ShiftChangeRequest : BaseEntity
{
    public const int ReasonMaxLength = 1000;

    private ShiftChangeRequest() { }

    public ShiftChangeRequest(
        ShiftAssignment assignment,
        DateTime scheduledStartUtc,
        DateTime scheduledEndUtc,
        string reason,
        DateTime createdAtUtc)
    {
        Id = Guid.NewGuid();
        UserId = assignment.EmployeeId;
        OriginalShiftAssignmentId = assignment.Id;
        ShiftAssignmentId = assignment.Id;
        WorkDate = assignment.WorkDate;
        ShiftName = assignment.Shift.Name;
        ScheduledStartUtc = scheduledStartUtc;
        ScheduledEndUtc = scheduledEndUtc;
        Reason = reason;
        Status = ShiftChangeRequestStatus.Pending;
        CreatedAt = createdAtUtc;
        CreatedBy = UserId.ToString();
    }

    public Guid UserId { get; private set; }
    public User User { get; private set; } = null!;

    /// <summary>
    /// Mã phân công tại thời điểm gửi, được giữ lại khi phân công bị gỡ.
    /// </summary>
    public Guid OriginalShiftAssignmentId { get; private set; }
    public Guid? ShiftAssignmentId { get; private set; }
    public ShiftAssignment? ShiftAssignment { get; private set; }
    public DateOnly WorkDate { get; private set; }
    public string ShiftName { get; private set; } = string.Empty;
    public DateTime ScheduledStartUtc { get; private set; }
    public DateTime ScheduledEndUtc { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public ShiftChangeRequestStatus Status { get; private set; }
}
