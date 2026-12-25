using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class MessagingService(
    ApplicationDbContext db,
    TimeProvider timeProvider,
    IMessageAttachmentStore attachmentStore) : IMessagingService
{
    private const int MaxPageSize = 100;

    public async Task<EmployeeConversationResponse> GetMyConversationAsync(
        Guid employeeId,
        CancellationToken ct)
    {
        await EnsureActiveUserAsync(employeeId, UserRole.Employee, ct);

        var conv = await db.Conversations
            .AsNoTracking()
            .Where(c => c.EmployeeId == employeeId)
            .Select(c => new
            {
                c.Id,
                c.CreatedAt,
                c.LastMessageAtUtc
            })
            .FirstOrDefaultAsync(ct);

        if (conv is null)
        {
            return new EmployeeConversationResponse(false, null, null, null);
        }

        return new EmployeeConversationResponse(
            true,
            conv.Id,
            AsUtc(conv.CreatedAt),
            conv.LastMessageAtUtc.HasValue ? AsUtc(conv.LastMessageAtUtc.Value) : null);
    }

    public async Task<MessagePageResponse> GetMyMessagesAsync(
        Guid employeeId,
        int page,
        int pageSize,
        DateTimeOffset? afterUtc,
        Guid? afterId,
        CancellationToken ct)
    {
        ValidatePaging(page, pageSize);
        await EnsureActiveUserAsync(employeeId, UserRole.Employee, ct);

        var conversationId = await db.Conversations
            .AsNoTracking()
            .Where(c => c.EmployeeId == employeeId)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct);

        if (!conversationId.HasValue)
        {
            return new MessagePageResponse(null, [], 0, page, pageSize, false, false);
        }

        return await QueryConversationMessagesAsync(
            conversationId.Value,
            employeeId,
            page,
            pageSize,
            afterUtc,
            afterId,
            ct);
    }

    public Task<MessageItemResponse> SendEmployeeMessageAsync(
        Guid employeeId,
        SendMessageRequest request,
        CancellationToken ct) =>
        SendEmployeeMessageAsync(employeeId, request?.Content, null, ct);

    public async Task<MessageItemResponse> SendEmployeeMessageAsync(
        Guid employeeId,
        string? rawContent,
        MessageAttachmentUpload? attachment,
        CancellationToken ct)
    {
        var sender = await EnsureActiveUserAsync(employeeId, UserRole.Employee, ct);
        var content = ValidateContent(rawContent, attachment is not null);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        StoredMessageAttachment? stored = null;
        if (attachment is not null)
        {
            stored = await attachmentStore.SaveAsync(attachment, ct);
        }

        try
        {
            var conversation = await db.Conversations
                .FirstOrDefaultAsync(c => c.EmployeeId == employeeId, ct);

            if (conversation is null)
            {
                var newConversation = new Conversation(employeeId, nowUtc);
                newConversation.RecordMessageSent(nowUtc, employeeId);
                var firstMessage = CreateMessage(newConversation.Id, employeeId, content, nowUtc, stored);

                db.Conversations.Add(newConversation);
                db.Messages.Add(firstMessage);

                try
                {
                    await db.SaveChangesAsync(ct);
                    return ToMessageDto(firstMessage, sender.FullName, sender.Role, employeeId);
                }
                catch (DbUpdateException)
                {
                    // Xử lý race condition nếu hai request cùng tạo cuộc hội thoại cho cùng Employee.
                    db.ChangeTracker.Clear();
                    conversation = await db.Conversations
                        .FirstOrDefaultAsync(c => c.EmployeeId == employeeId, ct);

                    if (conversation is null)
                    {
                        throw;
                    }
                }
            }

            var message = CreateMessage(conversation.Id, employeeId, content, nowUtc, stored);
            conversation.RecordMessageSent(nowUtc, employeeId);
            db.Messages.Add(message);
            await db.SaveChangesAsync(ct);

            return ToMessageDto(message, sender.FullName, sender.Role, employeeId);
        }
        catch
        {
            if (stored is not null)
            {
                attachmentStore.DeleteIfExists(stored.StoredFileName);
            }

            throw;
        }
    }

    public async Task<AdminConversationPageResponse> GetAdminConversationsAsync(
        Guid adminId,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        ValidatePaging(page, pageSize);
        await EnsureActiveSupportUserAsync(adminId, ct);

        var query =
            from c in db.Conversations.AsNoTracking()
            join u in db.Users.AsNoTracking() on c.EmployeeId equals u.Id
            join p in db.EmployeeProfiles.AsNoTracking()
                on u.Id equals p.UserId into profileGroup
            from profile in profileGroup.DefaultIfEmpty()
            select new
            {
                ConversationId = c.Id,
                c.EmployeeId,
                EmployeeName = profile != null ? profile.FullName : u.FullName,
                EmployeeCode = profile != null ? profile.EmployeeCode : null,
                c.LastMessageAtUtc,
                c.CreatedAt
            };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(x =>
                x.EmployeeName.ToLower().Contains(term) ||
                (x.EmployeeCode != null && x.EmployeeCode.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(ct);

        var paged = await query
            .OrderByDescending(x => x.LastMessageAtUtc ?? x.CreatedAt)
            .ThenByDescending(x => x.ConversationId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        if (paged.Count == 0)
        {
            return new AdminConversationPageResponse([], totalCount, page, pageSize, false);
        }

        var convIds = paged.Select(x => x.ConversationId).ToList();

        // Lấy tin nhắn cuối cùng cho từng cuộc hội thoại trong trang hiện tại (tránh N+1)
        var latestMessages = await db.Messages
            .AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId)
            .Select(g => g
                .OrderByDescending(m => m.SentAtUtc)
                .ThenByDescending(m => m.Id)
                .Select(m => new
                {
                    m.ConversationId,
                    m.Content,
                    m.StoredFileName,
                    m.OriginalFileName,
                    m.IsImage,
                    SenderRole = m.Sender.Role,
                    m.SentAtUtc
                })
                .First())
            .ToListAsync(ct);

        var latestMap = latestMessages.ToDictionary(x => x.ConversationId);

        var items = paged.Select(item =>
        {
            latestMap.TryGetValue(item.ConversationId, out var last);
            var hasAttachment = !string.IsNullOrEmpty(last?.StoredFileName);
            return new AdminConversationListItemResponse(
                item.ConversationId,
                item.EmployeeId,
                item.EmployeeName,
                item.EmployeeCode,
                last?.Content,
                last?.SenderRole.ToString(),
                item.LastMessageAtUtc.HasValue ? AsUtc(item.LastMessageAtUtc.Value) : null,
                AsUtc(item.CreatedAt),
                hasAttachment,
                last?.IsImage == true,
                last?.OriginalFileName);
        }).ToList();

        return new AdminConversationPageResponse(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    public async Task<MessagePageResponse> GetAdminConversationMessagesAsync(
        Guid adminId,
        Guid conversationId,
        int page,
        int pageSize,
        DateTimeOffset? afterUtc,
        Guid? afterId,
        CancellationToken ct)
    {
        ValidatePaging(page, pageSize);
        await EnsureActiveSupportUserAsync(adminId, ct);

        bool exists = await db.Conversations
            .AsNoTracking()
            .AnyAsync(c => c.Id == conversationId, ct);

        if (!exists)
        {
            throw new KeyNotFoundException("Không tìm thấy cuộc hội thoại.");
        }

        return await QueryConversationMessagesAsync(
            conversationId,
            adminId,
            page,
            pageSize,
            afterUtc,
            afterId,
            ct);
    }

    public Task<MessageItemResponse> SendAdminMessageAsync(
        Guid adminId,
        Guid conversationId,
        SendMessageRequest request,
        CancellationToken ct) =>
        SendAdminMessageAsync(adminId, conversationId, request?.Content, null, ct);

    public async Task<MessageItemResponse> SendAdminMessageAsync(
        Guid adminId,
        Guid conversationId,
        string? rawContent,
        MessageAttachmentUpload? attachment,
        CancellationToken ct)
    {
        var admin = await EnsureActiveSupportUserAsync(adminId, ct);
        var content = ValidateContent(rawContent, attachment is not null);

        var conversation = await db.Conversations
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy cuộc hội thoại.");

        StoredMessageAttachment? stored = null;
        if (attachment is not null)
        {
            stored = await attachmentStore.SaveAsync(attachment, ct);
        }

        try
        {
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var message = CreateMessage(conversation.Id, adminId, content, nowUtc, stored);
            conversation.RecordMessageSent(nowUtc, adminId);

            db.Messages.Add(message);
            await db.SaveChangesAsync(ct);

            return ToMessageDto(message, admin.FullName, admin.Role, adminId);
        }
        catch
        {
            if (stored is not null)
            {
                attachmentStore.DeleteIfExists(stored.StoredFileName);
            }

            throw;
        }
    }

    public async Task<MessageAttachmentFileResult> GetAttachmentAsync(
        Guid currentUserId,
        UserRole currentUserRole,
        Guid messageId,
        CancellationToken ct)
    {
        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u =>
                u.Id == currentUserId &&
                u.Role == currentUserRole &&
                u.Status == UserStatus.Active, ct);

        if (user is null)
        {
            throw new UnauthorizedAccessException("Tài khoản không hợp lệ hoặc đã bị khóa.");
        }

        var record = await db.Messages
            .AsNoTracking()
            .Where(m => m.Id == messageId)
            .Select(m => new
            {
                m.Id,
                ConversationEmployeeId = m.Conversation.EmployeeId,
                m.OriginalFileName,
                m.StoredFileName,
                m.ContentType,
                m.IsImage
            })
            .FirstOrDefaultAsync(ct);

        if (record is null || string.IsNullOrEmpty(record.StoredFileName))
        {
            throw new KeyNotFoundException("Không tìm thấy tệp đính kèm.");
        }

        if (user.Role == UserRole.Employee)
        {
            if (record.ConversationEmployeeId != currentUserId)
            {
                throw new MessagingForbiddenException("Bạn không có quyền truy cập tệp đính kèm của cuộc hội thoại này.");
            }
        }
        else if (user.Role is not (UserRole.Admin or UserRole.Manager))
        {
            throw new MessagingForbiddenException("Bạn không có quyền truy cập tệp đính kèm này.");
        }

        var stream = attachmentStore.OpenRead(record.StoredFileName)
            ?? throw new KeyNotFoundException("Tệp đính kèm không còn tồn tại trên hệ thống lưu trữ.");

        return new MessageAttachmentFileResult(
            stream,
            record.OriginalFileName ?? "attachment",
            record.ContentType ?? "application/octet-stream",
            record.IsImage == true);
    }

    private async Task<MessagePageResponse> QueryConversationMessagesAsync(
        Guid conversationId,
        Guid currentUserId,
        int page,
        int pageSize,
        DateTimeOffset? afterUtc,
        Guid? afterId,
        CancellationToken ct)
    {
        var baseQuery = db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId);

        if (afterUtc.HasValue)
        {
            var afterUtcDate = afterUtc.Value.UtcDateTime;
            var deltaRaw = await baseQuery
                .Where(m => m.SentAtUtc >= afterUtcDate)
                .OrderBy(m => m.SentAtUtc)
                .ThenBy(m => m.Id)
                .Select(m => new
                {
                    m.Id,
                    m.ConversationId,
                    m.SenderId,
                    SenderName = m.Sender.FullName,
                    SenderRole = m.Sender.Role,
                    m.Content,
                    m.SentAtUtc,
                    m.OriginalFileName,
                    m.StoredFileName,
                    m.ContentType,
                    m.FileSizeBytes,
                    m.IsImage
                })
                .Take(pageSize + 10)
                .ToListAsync(ct);

            var filtered = deltaRaw
                .Where(m => m.SentAtUtc > afterUtcDate ||
                            (m.SentAtUtc == afterUtcDate && (!afterId.HasValue || m.Id.CompareTo(afterId.Value) > 0)))
                .Take(pageSize)
                .Select(m => new MessageItemResponse(
                    m.Id,
                    m.ConversationId,
                    m.SenderId,
                    m.SenderName,
                    m.SenderRole.ToString(),
                    m.SenderId == currentUserId,
                    m.Content,
                    AsUtc(m.SentAtUtc),
                    ToAttachmentDto(m.Id, m.OriginalFileName, m.StoredFileName, m.ContentType, m.FileSizeBytes, m.IsImage)))
                .ToList();

            return new MessagePageResponse(
                conversationId,
                filtered,
                filtered.Count,
                1,
                pageSize,
                false,
                false);
        }

        var totalCount = await baseQuery.CountAsync(ct);

        var itemsRaw = await baseQuery
            .OrderBy(m => m.SentAtUtc)
            .ThenBy(m => m.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new
            {
                m.Id,
                m.ConversationId,
                m.SenderId,
                SenderName = m.Sender.FullName,
                SenderRole = m.Sender.Role,
                m.Content,
                m.SentAtUtc,
                m.OriginalFileName,
                m.StoredFileName,
                m.ContentType,
                m.FileSizeBytes,
                m.IsImage
            })
            .ToListAsync(ct);

        var items = itemsRaw
            .Select(m => new MessageItemResponse(
                m.Id,
                m.ConversationId,
                m.SenderId,
                m.SenderName,
                m.SenderRole.ToString(),
                m.SenderId == currentUserId,
                m.Content,
                AsUtc(m.SentAtUtc),
                ToAttachmentDto(m.Id, m.OriginalFileName, m.StoredFileName, m.ContentType, m.FileSizeBytes, m.IsImage)))
            .ToList();

        return new MessagePageResponse(
            conversationId,
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount,
            page > 1);
    }

    private async Task<User> EnsureActiveUserAsync(Guid userId, UserRole requiredRole, CancellationToken ct)
    {
        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u =>
                u.Id == userId &&
                u.Role == requiredRole &&
                u.Status == UserStatus.Active, ct);

        return user ?? throw new UnauthorizedAccessException("Tài khoản không hợp lệ hoặc đã bị khóa.");
    }

    private async Task<User> EnsureActiveSupportUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u =>
                u.Id == userId &&
                (u.Role == UserRole.Admin || u.Role == UserRole.Manager) &&
                u.Status == UserStatus.Active, ct);

        return user ?? throw new UnauthorizedAccessException("Tài khoản không hợp lệ hoặc đã bị khóa.");
    }

    private static string ValidateContent(string? content, bool hasAttachment)
    {
        var trimmed = content?.Trim() ?? string.Empty;
        if (!hasAttachment && string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("Vui lòng nhập nội dung tin nhắn hoặc chọn tệp đính kèm.");
        }

        if (trimmed.Length > Message.ContentMaxLength)
        {
            throw new ArgumentException($"Nội dung tin nhắn không được vượt quá {Message.ContentMaxLength} ký tự.");
        }

        return trimmed;
    }

    private static void ValidatePaging(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            throw new ArgumentException("Thông số phân trang không hợp lệ.");
        }
    }

    private static Message CreateMessage(
        Guid conversationId,
        Guid senderId,
        string content,
        DateTime sentAtUtc,
        StoredMessageAttachment? stored) =>
        stored is null
            ? new Message(conversationId, senderId, content, sentAtUtc)
            : new Message(
                conversationId,
                senderId,
                content,
                sentAtUtc,
                stored.OriginalFileName,
                stored.StoredFileName,
                stored.ContentType,
                stored.FileSizeBytes,
                stored.IsImage);

    private static MessageAttachmentResponse? ToAttachmentDto(
        Guid messageId,
        string? originalFileName,
        string? storedFileName,
        string? contentType,
        long? fileSizeBytes,
        bool? isImage)
    {
        if (string.IsNullOrEmpty(storedFileName)
            || string.IsNullOrEmpty(originalFileName)
            || string.IsNullOrEmpty(contentType)
            || !fileSizeBytes.HasValue
            || !isImage.HasValue)
        {
            return null;
        }

        return new MessageAttachmentResponse(
            originalFileName,
            contentType,
            fileSizeBytes.Value,
            isImage.Value,
            $"/api/messages/{messageId}/attachment");
    }

    private static MessageItemResponse ToMessageDto(
        Message message,
        string senderName,
        UserRole senderRole,
        Guid currentUserId) =>
        new(
            message.Id,
            message.ConversationId,
            message.SenderId,
            senderName,
            senderRole.ToString(),
            message.SenderId == currentUserId,
            message.Content,
            AsUtc(message.SentAtUtc),
            ToAttachmentDto(
                message.Id,
                message.OriginalFileName,
                message.StoredFileName,
                message.ContentType,
                message.FileSizeBytes,
                message.IsImage));

    private static DateTimeOffset AsUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
