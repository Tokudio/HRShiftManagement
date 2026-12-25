using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

// US 3.3 - Theo doi & xu ly du lieu cham cong
[ApiController]
[Route("api/manager/attendance")]
[Authorize(Roles = nameof(UserRole.Manager))]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ManagerAttendanceController(
    IManagerAttendanceService service) : ControllerBase
{
    // API 1: Lay danh sach nhan vien cho bo loc
    // GET /api/manager/attendance/employees
    [HttpGet("employees")]
    [ProducesResponseType<IReadOnlyList<AttendanceEmployeeOption>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AttendanceEmployeeOption>>> GetEmployees(
        CancellationToken ct)
    {
        var employees = await service.GetEmployeesAsync(ct);
        return Ok(employees);
    }

    // API 2: Lay du lieu cham cong
    // GET /api/manager/attendance
    [HttpGet]
    [ProducesResponseType<ManagerAttendanceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetReport(
        [FromQuery] Guid? employeeId,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery] bool? isLate = null,
        [FromQuery] string? status = null)
    {
        try
        {
            var result = await service.GetReportAsync(
                employeeId,
                fromDate,
                toDate,
                page,
                pageSize,
                ct,
                isLate,
                status);

            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // API 3: Chấm công bù
    [HttpPost("{shiftAssignmentId:guid}/manual-adjust")]
    [ProducesResponseType<ManagerAttendanceRow>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> ManualAdjust(
        Guid shiftAssignmentId,
        [FromBody] ManualAttendanceAdjustRequest request,
        CancellationToken ct) =>
        HandleAdjustmentAsync(managerId => service.ManualAdjustAsync(shiftAssignmentId, request, managerId, ct));

    // API 4: Đánh dấu vắng có phép (tùy chọn hưởng lương, mặc định false = 0đ)
    [HttpPost("{shiftAssignmentId:guid}/excused-absence")]
    [ProducesResponseType<ManagerAttendanceRow>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> MarkExcusedAbsence(
        Guid shiftAssignmentId,
        [FromBody] ExcusedAbsenceRequest request,
        CancellationToken ct) =>
        HandleAdjustmentAsync(managerId => service.MarkExcusedAbsenceAsync(shiftAssignmentId, request, managerId, ct));

    // API 5: Đánh dấu vắng không phép
    [HttpPost("{shiftAssignmentId:guid}/unexcused-absence")]
    [ProducesResponseType<ManagerAttendanceRow>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> MarkUnexcusedAbsence(
        Guid shiftAssignmentId,
        [FromBody] AttendanceReasonRequest request,
        CancellationToken ct) =>
        HandleAdjustmentAsync(managerId => service.MarkUnexcusedAbsenceAsync(shiftAssignmentId, request, managerId, ct));

    // API 6: Hủy ca
    [HttpPost("{shiftAssignmentId:guid}/cancel-shift")]
    [ProducesResponseType<ManagerAttendanceRow>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> CancelShift(
        Guid shiftAssignmentId,
        [FromBody] AttendanceReasonRequest request,
        CancellationToken ct) =>
        HandleAdjustmentAsync(managerId => service.CancelShiftAsync(shiftAssignmentId, request, managerId, ct));

    private async Task<IActionResult> HandleAdjustmentAsync(Func<Guid, Task<ManagerAttendanceRow>> action)
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(claim, out var managerId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await action(managerId));
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (AttendanceConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
