using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

// US 3.3 - Theo doi du lieu cham cong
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
    [ProducesResponseType<
        IReadOnlyList<AttendanceEmployeeOption>>(
        StatusCodes.Status200OK)]
    public async Task<ActionResult<
        IReadOnlyList<AttendanceEmployeeOption>>> GetEmployees(
        CancellationToken ct)
    {
        var employees = await service.GetEmployeesAsync(ct);

        return Ok(employees);
    }

    // API 2: Lay du lieu cham cong
    // GET /api/manager/attendance
    [HttpGet]
    [ProducesResponseType<ManagerAttendanceResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetReport(
        [FromQuery] Guid? employeeId,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery] bool? isLate = null)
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
                isLate);

            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }
}
