using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Domain.Entities;

namespace HRShiftManagement.Application.DTOs.Messaging;

public sealed class SendMessageRequest
{
    [StringLength(Message.ContentMaxLength, ErrorMessage = "Nội dung tin nhắn không được vượt quá 5000 ký tự.")]
    public string? Content { get; set; }
}

public sealed record MessageAttachmentResponse(
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    bool IsImage,
    string DownloadUrl);

public sealed record MessageAttachmentFileResult(
    Stream Stream,
    string OriginalFileName,
    string ContentType,
    bool IsImage);

public sealed class MessagingForbiddenException(string message) : Exception(message);

public sealed record EmployeeConversationResponse(
    bool Exists,
    Guid? ConversationId,
    DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? LastMessageAtUtc);

public sealed record MessageItemResponse(
    Guid Id,
    Guid ConversationId,
    Guid SenderId,
    string SenderName,
    string SenderRole,
    bool IsMine,
    string Content,
    DateTimeOffset SentAtUtc,
    MessageAttachmentResponse? Attachment = null);

public sealed record MessagePageResponse(
    Guid? ConversationId,
    IReadOnlyList<MessageItemResponse> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasNextPage,
    bool HasPreviousPage);

public sealed record AdminConversationListItemResponse(
    Guid ConversationId,
    Guid EmployeeId,
    string EmployeeName,
    string? EmployeeCode,
    string? LastMessageContent,
    string? LastMessageSenderRole,
    DateTimeOffset? LastMessageAtUtc,
    DateTimeOffset CreatedAtUtc,
    bool LastMessageHasAttachment = false,
    bool LastMessageIsImage = false,
    string? LastMessageAttachmentName = null);

public sealed record AdminConversationPageResponse(
    IReadOnlyList<AdminConversationListItemResponse> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasNextPage);

