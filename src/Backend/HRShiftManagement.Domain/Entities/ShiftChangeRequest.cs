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

    public string? RejectionReason { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }

    public void Approve(Guid managerId, DateTime reviewedAtUtc)
    {
        EnsurePending();
        if (managerId == Guid.Empty)
        {
            throw new ArgumentException("Manager ID không hợp lệ.");
        }

        Status = ShiftChangeRequestStatus.Approved;
        RejectionReason = null;
        ReviewedAtUtc = reviewedAtUtc;
        ReviewedByUserId = managerId;
        UpdatedAt = reviewedAtUtc;
        UpdatedBy = managerId.ToString();
    }

    public void Reject(Guid managerId, string reason, DateTime reviewedAtUtc)
    {
        EnsurePending();
        if (managerId == Guid.Empty)
        {
            throw new ArgumentException("Manager ID không hợp lệ.");
        }

        var trimmed = reason?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Vui lòng nhập lý do từ chối.");
        }

        if (trimmed.Length > ReasonMaxLength)
        {
            throw new ArgumentException("Lý do từ chối không được vượt quá 1000 ký tự.");
        }

        Status = ShiftChangeRequestStatus.Rejected;
        RejectionReason = trimmed;
        ReviewedAtUtc = reviewedAtUtc;
        ReviewedByUserId = managerId;
        UpdatedAt = reviewedAtUtc;
        UpdatedBy = managerId.ToString();
    }

    private void EnsurePending()
    {
        if (Status != ShiftChangeRequestStatus.Pending)
        {
            throw new InvalidOperationException("Chỉ có thể xử lý yêu cầu đổi ca đang chờ duyệt.");
        }
    }
}
