using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/messages")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class MessagesController(
    IMessagingService messagingService) : ControllerBase
{
    private const long MaxMultipartRequestBytes = 15L * 1024 * 1024;

    [HttpGet("my-conversation")]
    [Authorize(Roles = nameof(UserRole.Employee))]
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
    [Authorize(Roles = nameof(UserRole.Employee))]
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
    [Authorize(Roles = nameof(UserRole.Employee))]
    [RequestSizeLimit(MaxMultipartRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxMultipartRequestBytes)]
    [ProducesResponseType<MessageItemResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SendMessage(CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var employeeId))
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

                    var createdWithFile = await messagingService.SendEmployeeMessageAsync(
                        employeeId, content, upload, ct);
                    return StatusCode(StatusCodes.Status201Created, createdWithFile);
                }

                var createdFromForm = await messagingService.SendEmployeeMessageAsync(
                    employeeId, content, null, ct);
                return StatusCode(StatusCodes.Status201Created, createdFromForm);
            }

            SendMessageRequest? body;
            try
            {
                body = await Request.ReadFromJsonAsync<SendMessageRequest>(ct);
            }
            catch (JsonException)
            {
                return BadRequest(new { message = "Dữ liệu tin nhắn không hợp lệ." });
            }

            var created = await messagingService.SendEmployeeMessageAsync(
                employeeId, body?.Content, null, ct);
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
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("{messageId:guid}/attachment")]
    [Authorize(Roles = "Employee,Admin,Manager")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAttachment(
        Guid messageId,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        if (!TryGetCurrentUserId(out var currentUserId) || !TryGetCurrentUserRole(out var currentUserRole))
        {
            return Unauthorized();
        }

        try
        {
            var result = await messagingService.GetAttachmentAsync(
                currentUserId, currentUserRole, messageId, ct);

            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Cache-Control"] = "private, no-store";

            if (download || !result.IsImage)
            {
                return File(result.Stream, result.ContentType, result.OriginalFileName);
            }

            var inlineDisposition = new ContentDispositionHeaderValue("inline");
            inlineDisposition.SetHttpFileName(result.OriginalFileName);
            Response.Headers[HeaderNames.ContentDisposition] = inlineDisposition.ToString();
            return File(result.Stream, result.ContentType);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (MessagingForbiddenException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? User.FindFirstValue("sub");
        return Guid.TryParse(claim, out userId);
    }

    private bool TryGetCurrentUserRole(out UserRole role)
    {
        var claim = User.FindFirstValue(ClaimTypes.Role)
                    ?? User.FindFirstValue("role");
        return Enum.TryParse(claim, ignoreCase: true, out role);
    }
}

