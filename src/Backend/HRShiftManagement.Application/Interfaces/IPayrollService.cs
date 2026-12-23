using HRShiftManagement.Application.DTOs.Payroll;

namespace HRShiftManagement.Application.Interfaces;

public interface IPayrollService
{
    Task<PayrollPreviewResponse> PreviewPayrollAsync(int year, int month, CancellationToken ct);
    Task<PayrollSummary> ConfirmAsync(ConfirmPayrollRequest request, Guid managerId, CancellationToken ct);
    Task<PayrollHistoryPage> GetHistoryAsync(int page, int pageSize, int? year, int? month, CancellationToken ct);
    Task<PayrollDetail?> GetDetailAsync(Guid id, CancellationToken ct);
}
