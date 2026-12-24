using HRShiftManagement.Application.DTOs.Reports;

namespace HRShiftManagement.Application.Interfaces;

// US 6.1 - Xem bao cao nhan su
public interface IHrReportService
{
    // Lay bao cao nhan su theo khoang thoi gian
    Task<HrReportResponse> GetReportAsync(
        HrReportQuery query,
        CancellationToken ct);
}