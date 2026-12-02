using HRShiftManagement.Domain.Common;
using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Domain.Entities;

public sealed class LeaveRequest : BaseEntity
{
    public const int ReasonMaxLength = 1000;

    private LeaveRequest() { }

    public LeaveRequest(Guid userId, DateTime startTimeUtc, DateTime endTimeUtc, string reason, DateTime createdAtUtc)
    {
        Id = Guid.NewGuid();
        UserId = userId;
        StartTimeUtc = startTimeUtc;
        EndTimeUtc = endTimeUtc;
        Reason = reason;
        Status = LeaveRequestStatus.Pending;
        CreatedAt = createdAtUtc;
        CreatedBy = userId.ToString();
    }

    public Guid UserId { get; private set; }
    public User User { get; private set; } = null!;
    public DateTime StartTimeUtc { get; private set; }
    public DateTime EndTimeUtc { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public LeaveRequestStatus Status { get; private set; }
}
