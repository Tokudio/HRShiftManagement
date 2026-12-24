using HRShiftManagement.Application.DTOs.ShiftChangeRequests;

namespace HRShiftManagement.Application.Interfaces;

public interface IManagerShiftChangeRequestService
{
    Task<ManagerShiftChangeRequestPage> GetRequestsAsync(
        string? status,
        Guid? employeeId,
        int page,
        int pageSize,
        CancellationToken ct);

    Task<ShiftChangeDecisionResponse> ApproveAsync(
        Guid requestId,
        Guid managerId,
        ApproveShiftChangeRequest? request,
        CancellationToken ct);

    Task<ShiftChangeDecisionResponse> RejectAsync(
        Guid requestId,
        Guid managerId,
        string reason,
        CancellationToken ct);
}

