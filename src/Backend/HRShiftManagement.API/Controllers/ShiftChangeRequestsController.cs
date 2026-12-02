using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftChangeRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/shift-change-requests")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ShiftChangeRequestsController(IShiftChangeRequestService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ShiftChangeRequestResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Create(CreateShiftChangeRequest request, CancellationToken ct) =>
        ForEmployeeAsync(async userId =>
            StatusCode(StatusCodes.Status201Created, await service.CreateAsync(userId, request, ct)));

    [HttpGet("me")]
    [ProducesResponseType<ShiftChangeRequestPage>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<IActionResult> GetMyRequests(
        CancellationToken ct,
        [FromQuery, Range(1, ShiftChangeRequestPage.MaxPage)] int page = 1,
        [FromQuery, Range(1, ShiftChangeRequestPage.MaxPageSize)] int pageSize = ShiftChangeRequestPage.DefaultPageSize) =>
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
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Không tìm thấy phân công." });
        }
        catch (ShiftChangeRequestConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ShiftChangeRequestTemporarilyUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Chưa thể xử lý yêu cầu đổi ca. Hãy kiểm tra danh sách trước khi gửi lại." });
        }
    }
}
