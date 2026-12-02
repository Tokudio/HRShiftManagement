using HRShiftManagement.Application.DTOs.LeaveRequests;

namespace HRShiftManagement.Application.Interfaces;

public interface ILeaveRequestService
{
    Task<LeaveRequestResponse> CreateAsync(Guid userId, CreateLeaveRequest request, CancellationToken ct);
    Task<LeaveRequestPage> GetMyRequestsAsync(Guid userId, int page, int pageSize, CancellationToken ct);
}
