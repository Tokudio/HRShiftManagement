using HRShiftManagement.Application.DTOs.ShiftChangeRequests;

namespace HRShiftManagement.Application.Interfaces;

public interface IShiftChangeRequestService
{
    Task<ShiftChangeRequestResponse> CreateAsync(Guid userId, CreateShiftChangeRequest request, CancellationToken ct);
    Task<ShiftChangeRequestPage> GetMyRequestsAsync(Guid userId, int page, int pageSize, CancellationToken ct);
}
