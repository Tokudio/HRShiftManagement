using HRShiftManagement.Application.DTOs.Attendance;

namespace HRShiftManagement.Application.Interfaces;

public interface IManagerAttendanceService
{
    // Lay danh sach nhan vien cho bo loc
    Task<IReadOnlyList<AttendanceEmployeeOption>>
        GetEmployeesAsync(CancellationToken ct);

    // Lay danh sach cham cong theo bo loc
    Task<ManagerAttendanceResponse> GetReportAsync(
        Guid? employeeId,
        DateOnly? fromDate,
        DateOnly? toDate,
        int page,
        int pageSize,
        CancellationToken ct,
        bool? isLate = null,
        string? status = null);

    Task<ManagerAttendanceRow> ManualAdjustAsync(
        Guid shiftAssignmentId,
        ManualAttendanceAdjustRequest request,
        Guid managerId,
        CancellationToken ct);

    Task<ManagerAttendanceRow> MarkExcusedAbsenceAsync(
        Guid shiftAssignmentId,
        ExcusedAbsenceRequest request,
        Guid managerId,
        CancellationToken ct);

    Task<ManagerAttendanceRow> MarkUnexcusedAbsenceAsync(
        Guid shiftAssignmentId,
        AttendanceReasonRequest request,
        Guid managerId,
        CancellationToken ct);

    Task<ManagerAttendanceRow> CancelShiftAsync(
        Guid shiftAssignmentId,
        AttendanceReasonRequest request,
        Guid managerId,
        CancellationToken ct);
}
