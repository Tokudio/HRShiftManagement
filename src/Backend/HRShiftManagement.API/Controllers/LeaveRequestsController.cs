using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.LeaveRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/leave-requests")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class LeaveRequestsController(ILeaveRequestService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<LeaveRequestResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Create(CreateLeaveRequest request, CancellationToken ct) =>
        ForEmployeeAsync(async userId =>
            StatusCode(StatusCodes.Status201Created, await service.CreateAsync(userId, request, ct)));

    [HttpGet("me")]
    [ProducesResponseType<LeaveRequestPage>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<IActionResult> GetMyRequests(
        CancellationToken ct,
        [FromQuery, Range(1, LeaveRequestPage.MaxPage)] int page = 1,
        [FromQuery, Range(1, LeaveRequestPage.MaxPageSize)] int pageSize = LeaveRequestPage.DefaultPageSize) =>
        ForEmployeeAsync(async userId => Ok(await service.GetMyRequestsAsync(userId, page, pageSize, ct)));

    private async Task<IActionResult> ForEmployeeAsync(Func<Guid, Task<IActionResult>> action)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
            return Unauthorized(new { message = "Không xác định được tài khoản nhân viên." });

        try
        {
            return await action(userId);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (LeaveRequestOverlapException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (LeaveRequestTemporarilyUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Chưa thể xử lý yêu cầu nghỉ phép. Hãy kiểm tra lại danh sách trước khi gửi lại." });
        }
    }
}
