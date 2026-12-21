using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/messages")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class MessagesController(
    IMessagingService messagingService) : ControllerBase
{
    [HttpGet("my-conversation")]
    [ProducesResponseType<EmployeeConversationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyConversation(CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var employeeId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await messagingService.GetMyConversationAsync(employeeId, ct);
            return Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("my-conversation/messages")]
    [ProducesResponseType<MessagePageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetMyMessages(
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 30,
        [FromQuery] DateTimeOffset? afterUtc = null,
        [FromQuery] Guid? afterId = null)
    {
        if (!TryGetCurrentUserId(out var employeeId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await messagingService.GetMyMessagesAsync(
                employeeId, page, pageSize, afterUtc, afterId, ct);
            return Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("my-conversation/messages")]
    [ProducesResponseType<MessageItemResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SendMessage(
        [FromBody] SendMessageRequest request,
        CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var employeeId))
        {
            return Unauthorized();
        }

        try
        {
            var created = await messagingService.SendEmployeeMessageAsync(employeeId, request, ct);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? User.FindFirstValue("sub");
        return Guid.TryParse(claim, out userId);
    }
}

