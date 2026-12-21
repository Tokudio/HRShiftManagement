using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/admin/conversations")]
[Authorize(Roles = nameof(UserRole.Admin))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminConversationsController(
    IMessagingService messagingService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AdminConversationPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetConversations(
        [FromQuery] string? search,
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20)
    {
        if (!TryGetCurrentUserId(out var adminId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await messagingService.GetAdminConversationsAsync(adminId, search, page, pageSize, ct);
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

    [HttpGet("{conversationId:guid}/messages")]
    [ProducesResponseType<MessagePageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetConversationMessages(
        Guid conversationId,
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 30,
        [FromQuery] DateTimeOffset? afterUtc = null,
        [FromQuery] Guid? afterId = null)
    {
        if (!TryGetCurrentUserId(out var adminId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await messagingService.GetAdminConversationMessagesAsync(
                adminId, conversationId, page, pageSize, afterUtc, afterId, ct);
            return Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{conversationId:guid}/messages")]
    [ProducesResponseType<MessageItemResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendReply(
        Guid conversationId,
        [FromBody] SendMessageRequest request,
        CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var adminId))
        {
            return Unauthorized();
        }

        try
        {
            var created = await messagingService.SendAdminMessageAsync(
                adminId, conversationId, request, ct);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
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
