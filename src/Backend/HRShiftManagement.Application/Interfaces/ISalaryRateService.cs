using HRShiftManagement.Application.DTOs.Payroll;

namespace HRShiftManagement.Application.Interfaces;

public interface ISalaryRateService
{
    Task<SalaryRatePageResponse> GetCurrentRatesAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken ct);

    Task<EmployeeSalaryRateHistoryResponse> GetHistoryByUserAsync(
        Guid userId,
        CancellationToken ct);

    Task<EmployeeSalaryRateHistoryItem> CreateAsync(
        CreateSalaryRateRequest request,
        Guid managerId,
        CancellationToken ct);

    Task<EmployeeSalaryRateHistoryItem> UpdateAsync(
        Guid id,
        UpdateSalaryRateRequest request,
        Guid managerId,
        CancellationToken ct);
}

