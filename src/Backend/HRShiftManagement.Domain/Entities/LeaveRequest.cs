using HRShiftManagement.Domain.Common;
using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Domain.Entities;

// US 4.1 - Tao don nghi phep
// US 4.2 - Phe duyet hoac tu choi don nghi phep
public sealed class LeaveRequest : BaseEntity
{
    public const int ReasonMaxLength = 1000;

    // Khoi tao rong cho Entity Framework
    private LeaveRequest() { }

    // ==========================================
    // 1. TAO DON NGHI PHEP - US 4.1
    // ==========================================

    public LeaveRequest(
        Guid userId,
        DateTime startTimeUtc,
        DateTime endTimeUtc,
        string reason,
        DateTime createdAtUtc)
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

    // ==========================================
    // 2. THONG TIN DON NGHI PHEP
    // ==========================================

    public Guid UserId { get; private set; }

    public User User { get; private set; } = null!;

    public DateTime StartTimeUtc { get; private set; }

    public DateTime EndTimeUtc { get; private set; }

    public string Reason { get; private set; }
        = string.Empty;

    public LeaveRequestStatus Status { get; private set; }

    // ==========================================
    // 3. THONG TIN XU LY DON - US 4.2
    // ==========================================

    // Ly do khi Manager tu choi don
    public string? RejectionReason { get; private set; }

    // Thoi gian Manager xu ly don
    public DateTime? ReviewedAtUtc { get; private set; }

    // ID cua Manager xu ly don
    public Guid? ReviewedByUserId { get; private set; }

    // ==========================================
    // 4. PHE DUYET DON NGHI PHEP
    // ==========================================

    public void Approve(
        Guid managerId,
        DateTime reviewedAtUtc)
    {
        EnsurePending();

        if (managerId == Guid.Empty)
        {
            throw new ArgumentException(
                "Manager ID không hợp lệ.");
        }

        Status = LeaveRequestStatus.Approved;

        RejectionReason = null;

        ReviewedAtUtc = reviewedAtUtc;
        ReviewedByUserId = managerId;

        UpdatedAt = reviewedAtUtc;
        UpdatedBy = managerId.ToString();
    }

    // ==========================================
    // 5. TU CHOI DON NGHI PHEP
    // ==========================================

    public void Reject(
        Guid managerId,
        string reason,
        DateTime reviewedAtUtc)
    {
        EnsurePending();

        if (managerId == Guid.Empty)
        {
            throw new ArgumentException(
                "Manager ID không hợp lệ.");
        }

        var trimmedReason = reason?.Trim();

        // Khong cho phep tu choi ma khong co ly do
        if (string.IsNullOrWhiteSpace(trimmedReason))
        {
            throw new ArgumentException(
                "Vui lòng nhập lý do từ chối.");
        }

        if (trimmedReason.Length > ReasonMaxLength)
        {
            throw new ArgumentException(
                "Lý do từ chối không được vượt quá 1000 ký tự.");
        }

        Status = LeaveRequestStatus.Rejected;

        RejectionReason = trimmedReason;

        ReviewedAtUtc = reviewedAtUtc;
        ReviewedByUserId = managerId;

        UpdatedAt = reviewedAtUtc;
        UpdatedBy = managerId.ToString();
    }

    // ==========================================
    // 6. KIEM TRA TRANG THAI DON
    // ==========================================

    private void EnsurePending()
    {
        if (Status != LeaveRequestStatus.Pending)
        {
            throw new InvalidOperationException(
                "Chỉ có thể xử lý đơn nghỉ phép đang chờ duyệt.");
        }
    }
}
