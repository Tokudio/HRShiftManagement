using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/attendance")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AttendanceController(IAttendanceService service) : ControllerBase
{
    [HttpPost("check-in")]
    [ProducesResponseType<AttendanceResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> CheckIn(CheckInRequest request, CancellationToken ct) =>
        ForEmployeeAsync(async userId => request.ShiftAssignmentId != Guid.Empty
            ? StatusCode(StatusCodes.Status201Created, await service.CheckInAsync(userId, request.ShiftAssignmentId, ct))
            : InvalidAssignmentId());

    [HttpPost("check-out")]
    [ProducesResponseType<AttendanceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> CheckOut(CheckOutRequest request, CancellationToken ct) =>
        ForEmployeeAsync(async userId => request.ShiftAssignmentId != Guid.Empty
            ? Ok(await service.CheckOutAsync(userId, request.ShiftAssignmentId, ct))
            : InvalidAssignmentId());

    [HttpGet("me")]
    [ProducesResponseType<CurrentAttendanceResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetCurrent(CancellationToken ct) =>
        ForEmployeeAsync(async userId => Ok(await service.GetCurrentAsync(userId, ct)));

    [HttpGet("me/history")]
    [ProducesResponseType<AttendanceHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<IActionResult> GetHistory(
        CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20) =>
        ForEmployeeAsync(async userId => Ok(await service.GetHistoryAsync(userId, page, pageSize, ct)));

    private async Task<IActionResult> ForEmployeeAsync(Func<Guid, Task<IActionResult>> action)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
            return Unauthorized(new { message = "Không xác định được tài khoản nhân viên." });

        try
        {
            return await action(userId);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (AttendanceConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    private BadRequestObjectResult InvalidAssignmentId() =>
        BadRequest(new { message = "Mã phân công không hợp lệ." });
}
