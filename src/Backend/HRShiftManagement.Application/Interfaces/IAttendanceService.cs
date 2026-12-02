using HRShiftManagement.Application.DTOs.Attendance;

namespace HRShiftManagement.Application.Interfaces;

/// <summary>
/// Quản lý chấm công theo tài khoản Employee đã được xác thực.
/// </summary>
public interface IAttendanceService
{
    Task<AttendanceResponse> CheckInAsync(Guid userId, Guid shiftAssignmentId, CancellationToken ct);
    Task<AttendanceResponse> CheckOutAsync(Guid userId, Guid shiftAssignmentId, CancellationToken ct);
    Task<CurrentAttendanceResponse> GetCurrentAsync(Guid userId, CancellationToken ct);
    Task<AttendanceHistoryResponse> GetHistoryAsync(Guid userId, int page, int pageSize, CancellationToken ct);
}
