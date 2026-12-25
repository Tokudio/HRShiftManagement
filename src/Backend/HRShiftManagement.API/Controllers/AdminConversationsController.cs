using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/admin/conversations")]
[Authorize(Roles = "Admin,Manager")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminConversationsController(
    IMessagingService messagingService) : ControllerBase
{
    private const long MaxMultipartRequestBytes = 15L * 1024 * 1024;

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
    [RequestSizeLimit(MaxMultipartRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxMultipartRequestBytes)]
    [ProducesResponseType<MessageItemResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendReply(
        Guid conversationId,
        CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var adminId))
        {
            return Unauthorized();
        }

        try
        {
            if (Request.HasFormContentType)
            {
                var form = await Request.ReadFormAsync(ct);
                var content = form["content"].FirstOrDefault();
                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();

                if (file is not null)
                {
                    if (file.Length <= 0)
                    {
                        return BadRequest(new { message = "Tệp đính kèm không được rỗng (0 byte)." });
                    }

                    if (file.Length > Message.MaxAttachmentSizeBytes)
                    {
                        return BadRequest(new { message = "Tệp đính kèm không được vượt quá 10 MB." });
                    }

                    await using var stream = file.OpenReadStream();
                    var upload = new MessageAttachmentUpload(
                        stream,
                        file.FileName,
                        file.ContentType ?? string.Empty,
                        file.Length);

                    var createdWithFile = await messagingService.SendAdminMessageAsync(
                        adminId, conversationId, content, upload, ct);
                    return StatusCode(StatusCodes.Status201Created, createdWithFile);
                }

                var createdFromForm = await messagingService.SendAdminMessageAsync(
                    adminId, conversationId, content, null, ct);
                return StatusCode(StatusCodes.Status201Created, createdFromForm);
            }

            SendMessageRequest? body;
            try
            {
                body = await Request.ReadFromJsonAsync<SendMessageRequest>(ct);
            }
            catch (JsonException)
            {
                return BadRequest(new { message = "Dữ liệu phản hồi không hợp lệ." });
            }

            var created = await messagingService.SendAdminMessageAsync(
                adminId, conversationId, body?.Content, null, ct);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (InvalidDataException)
        {
            return BadRequest(new { message = "Tệp đính kèm không được vượt quá 10 MB." });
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
