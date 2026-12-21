using HRShiftManagement.Application.DTOs.Messaging;

namespace HRShiftManagement.Application.Interfaces;

public interface IMessagingService
{
    Task<EmployeeConversationResponse> GetMyConversationAsync(
        Guid employeeId,
        CancellationToken ct);

    Task<MessagePageResponse> GetMyMessagesAsync(
        Guid employeeId,
        int page,
        int pageSize,
        DateTimeOffset? afterUtc,
        Guid? afterId,
        CancellationToken ct);

    Task<MessageItemResponse> SendEmployeeMessageAsync(
        Guid employeeId,
        SendMessageRequest request,
        CancellationToken ct);

    Task<AdminConversationPageResponse> GetAdminConversationsAsync(
        Guid adminId,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct);

    Task<MessagePageResponse> GetAdminConversationMessagesAsync(
        Guid adminId,
        Guid conversationId,
        int page,
        int pageSize,
        DateTimeOffset? afterUtc,
        Guid? afterId,
        CancellationToken ct);

    Task<MessageItemResponse> SendAdminMessageAsync(
        Guid adminId,
        Guid conversationId,
        SendMessageRequest request,
        CancellationToken ct);
}
