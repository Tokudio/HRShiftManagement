using HRShiftManagement.Application.DTOs.EmployeeDashboard;

namespace HRShiftManagement.Application.Interfaces;

public interface IEmployeeDashboardService
{
    Task<EmployeeDashboardResponse?> GetDashboardAsync(Guid userId, CancellationToken ct);
}

