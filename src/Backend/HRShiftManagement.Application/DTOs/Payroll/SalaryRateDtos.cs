using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Application.DTOs.Payroll;

public sealed record EmployeeSalaryRateSummaryItem(
    Guid UserId,
    string? EmployeeCode,
    string FullName,
    string? Department,
    UserStatus AccountStatus,
    Guid? CurrentRateId,
    decimal? HourlyRate,
    int? EffectiveYear,
    int? EffectiveMonth,
    bool HasRate);

public sealed record SalaryRatePageResponse(
    IReadOnlyList<EmployeeSalaryRateSummaryItem> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasNextPage);

public sealed record EmployeeSalaryRateHistoryItem(
    Guid Id,
    Guid UserId,
    decimal HourlyRate,
    int EffectiveYear,
    int EffectiveMonth,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    bool IsUsedInConfirmedPayroll);

public sealed record EmployeeSalaryRateHistoryResponse(
    Guid UserId,
    string? EmployeeCode,
    string FullName,
    string? Department,
    IReadOnlyList<EmployeeSalaryRateHistoryItem> Rates);

public sealed class CreateSalaryRateRequest
{
    [Required]
    public Guid UserId { get; set; }

    [Range(0.01, 100000000)]
    public decimal HourlyRate { get; set; }

    [Range(2000, 2100)]
    public int EffectiveYear { get; set; }

    [Range(1, 12)]
    public int EffectiveMonth { get; set; }
}

public sealed class UpdateSalaryRateRequest
{
    [Range(0.01, 100000000)]
    public decimal HourlyRate { get; set; }
}

