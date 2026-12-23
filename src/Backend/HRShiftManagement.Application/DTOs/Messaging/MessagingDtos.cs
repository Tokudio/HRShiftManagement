using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Domain.Entities;

namespace HRShiftManagement.Application.DTOs.Messaging;

public sealed class SendMessageRequest
{
    [Required(ErrorMessage = "Nội dung tin nhắn không được để trống.")]
    [StringLength(Message.ContentMaxLength, ErrorMessage = "Nội dung tin nhắn không được vượt quá 5000 ký tự.")]
    public string Content { get; set; } = string.Empty;
}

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
    DateTimeOffset SentAtUtc);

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
    DateTimeOffset CreatedAtUtc);

public sealed record AdminConversationPageResponse(
    IReadOnlyList<AdminConversationListItemResponse> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasNextPage);

