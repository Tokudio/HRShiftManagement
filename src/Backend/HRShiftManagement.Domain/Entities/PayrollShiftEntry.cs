namespace HRShiftManagement.Domain.Entities;

/// <summary>
/// Lưu vết ca làm việc đã được chốt vào một bảng lương chính thức để chống tính trùng lương.
/// </summary>
public sealed class PayrollShiftEntry
{
    public Guid Id { get; init; }
    public Guid PayrollId { get; init; }
    public Payroll Payroll { get; init; } = null!;
    public Guid PayrollItemId { get; init; }
    public PayrollItem PayrollItem { get; init; } = null!;
    public Guid UserId { get; init; }
    public Guid OriginalShiftAssignmentId { get; init; }
    public Guid? AttendanceId { get; init; }
    public DateOnly WorkDate { get; init; }
    public int ValidWorkingMinutes { get; init; }
    public decimal RoundedHours { get; init; }
    public decimal HourlyRate { get; init; }
    public decimal Amount { get; init; }
    public string AttendanceStatus { get; init; } = string.Empty;
}

