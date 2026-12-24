using HRShiftManagement.Application.DTOs.Performance;

namespace HRShiftManagement.Application.Interfaces;

// US 5.3 - Theo doi hieu suat nhan vien
public interface IManagerPerformanceService
{
    // 1. Lay danh sach nhan vien cho bo loc
    Task<IReadOnlyList<PerformanceEmployeeOption>>
        GetEmployeesAsync(
            CancellationToken ct);

    // 2. Lay bao cao hieu suat nhan vien
    Task<ManagerPerformanceResponse> GetReportAsync(
        ManagerPerformanceQuery query,
        CancellationToken ct);
}