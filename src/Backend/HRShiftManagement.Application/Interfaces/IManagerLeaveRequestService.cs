using HRShiftManagement.Application.DTOs.LeaveRequests;

namespace HRShiftManagement.Application.Interfaces;

// US 4.2 - Manager duyet hoac tu choi don nghi phep

public interface IManagerLeaveRequestService
{
    // 1. Lay tat ca don nghi phep
    // Pending, Approved, Rejected
    Task<ManagerLeaveRequestPage> GetAllAsync(
        int page,
        int pageSize,
        CancellationToken ct);

    // 2. Lay don dang cho duyet
    Task<ManagerLeaveRequestPage> GetPendingAsync(
        int page,
        int pageSize,
        CancellationToken ct);

    // 3. Phe duyet don nghi phep
    Task<LeaveDecisionResponse> ApproveAsync(
        Guid requestId,
        Guid managerId,
        CancellationToken ct);

    // 4. Tu choi don, bat buoc co ly do
    Task<LeaveDecisionResponse> RejectAsync(
        Guid requestId,
        Guid managerId,
        string reason,
        CancellationToken ct);
}
