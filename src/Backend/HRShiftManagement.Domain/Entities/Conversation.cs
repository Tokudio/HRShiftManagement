using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

/// <summary>
/// Cuộc hội thoại hỗ trợ 1-1 giữa một nhân viên (Employee) và bộ phận Quản lý / Admin.
/// </summary>
public sealed class Conversation : BaseEntity
{
    private Conversation() { }

    public Conversation(Guid employeeId, DateTime createdAtUtc)
    {
        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("Mã tài khoản nhân viên không hợp lệ.", nameof(employeeId));
        }

        Id = Guid.NewGuid();
        EmployeeId = employeeId;
        CreatedAt = createdAtUtc;
        UpdatedAt = createdAtUtc;
        CreatedBy = employeeId.ToString();
    }

    public Guid EmployeeId { get; private set; }
    public User Employee { get; private set; } = null!;

    public DateTime? LastMessageAtUtc { get; private set; }

    public ICollection<Message> Messages { get; private set; } = new List<Message>();

    public void RecordMessageSent(DateTime sentAtUtc, Guid senderId)
    {
        LastMessageAtUtc = sentAtUtc;
        UpdatedAt = sentAtUtc;
        UpdatedBy = senderId.ToString();
    }
}

