namespace HRShiftManagement.Domain.Entities;

public sealed class Payroll
{
    public const decimal MaxAmount = 999999999999999999m;
    public Guid Id { get; init; }
    public int Year { get; init; }
    public int Month { get; init; }
    public DateOnly FromDate { get; init; }
    public DateOnly ToDate { get; init; }
    public DateOnly PeriodStart { get; init; }
    public DateOnly PeriodEndExclusive { get; init; }
    public int TotalEmployees { get; init; }
    public long TotalWorkingMinutes { get; init; }
    public decimal TotalAmount { get; init; }
    public string Currency { get; init; } = "VND";
    public string PreviewHash { get; init; } = null!;
    public int CalculationVersion { get; init; }
    public DateTimeOffset ConfirmedAtUtc { get; init; }
    public Guid ConfirmedByUserId { get; init; }
    public ICollection<PayrollItem> Items { get; init; } = new List<PayrollItem>();
    public ICollection<PayrollShiftEntry> ShiftEntries { get; init; } = new List<PayrollShiftEntry>();
}
