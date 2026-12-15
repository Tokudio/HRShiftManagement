namespace HRShiftManagement.Domain.Entities;

public sealed class PayrollItem
{
    public Guid Id { get; init; }
    public Guid PayrollId { get; init; }
    public Payroll Payroll { get; init; } = null!;
    public Guid UserId { get; init; }
    public string EmployeeCodeSnapshot { get; init; } = null!;
    public string FullNameSnapshot { get; init; } = null!;
    public Guid? SalaryRateId { get; init; }
    public decimal? HourlyRateSnapshot { get; init; }
    public int? EffectiveYearSnapshot { get; init; }
    public int? EffectiveMonthSnapshot { get; init; }
    public long TotalWorkingMinutes { get; init; }
    public decimal TotalSalary { get; init; }
    public int AttendanceCount { get; init; }
    public string EvidenceJson { get; init; } = null!;
}
