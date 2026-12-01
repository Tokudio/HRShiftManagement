using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.Notifications;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Configurations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class NotificationsController(
    INotificationService service,
    IOptions<NotificationOptions> options) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<NotificationPage>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(
        CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20) =>
        ForEmployeeAsync(async userId => Ok(await service.ListAsync(userId, page, pageSize, ct)));

    [HttpGet("unread-count")]
    [ProducesResponseType<UnreadNotificationCount>(StatusCodes.Status200OK)]
    public Task<IActionResult> UnreadCount(CancellationToken ct) =>
        ForEmployeeAsync(async userId => Ok(new UnreadNotificationCount(await service.GetUnreadCountAsync(userId, ct))));

    [HttpPatch("{id:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> MarkRead(Guid id, CancellationToken ct) =>
        ForEmployeeAsync(async userId => await service.MarkReadAsync(userId, id, ct)
            ? NoContent()
            : NotFound(new { message = "Không tìm thấy thông báo." }));

    [HttpPatch("read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> MarkAllRead(CancellationToken ct) =>
        ForEmployeeAsync(async userId =>
        {
            await service.MarkAllReadAsync(userId, ct);
            return NoContent();
        });

    private async Task<IActionResult> ForEmployeeAsync(Func<Guid, Task<IActionResult>> action)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId == Guid.Empty)
            return Unauthorized(new { message = "Không xác định được tài khoản nhân viên." });

        if (!options.Value.Enabled)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Thông báo chưa được kích hoạt." });

        return await action(userId);
    }
}
