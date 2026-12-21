using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

/// <summary>
/// Tin nhắn văn bản trong một cuộc hội thoại hỗ trợ Employee - HR/Admin.
/// </summary>
public sealed class Message : BaseEntity
{
    public const int ContentMaxLength = 5000;

    private Message() { }

    public Message(
        Guid conversationId,
        Guid senderId,
        string content,
        DateTime sentAtUtc)
    {
        if (conversationId == Guid.Empty)
        {
            throw new ArgumentException("Mã cuộc hội thoại không hợp lệ.", nameof(conversationId));
        }

        if (senderId == Guid.Empty)
        {
            throw new ArgumentException("Mã người gửi không hợp lệ.", nameof(senderId));
        }

        var trimmed = content?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Nội dung tin nhắn không được để trống.", nameof(content));
        }

        if (trimmed.Length > ContentMaxLength)
        {
            throw new ArgumentException(
                $"Nội dung tin nhắn không được vượt quá {ContentMaxLength} ký tự.",
                nameof(content));
        }

        Id = Guid.NewGuid();
        ConversationId = conversationId;
        SenderId = senderId;
        Content = trimmed;
        SentAtUtc = sentAtUtc;
        CreatedAt = sentAtUtc;
        CreatedBy = senderId.ToString();
    }

    public Guid ConversationId { get; private set; }
    public Conversation Conversation { get; private set; } = null!;

    public Guid SenderId { get; private set; }
    public User Sender { get; private set; } = null!;

    public string Content { get; private set; } = string.Empty;
    public DateTime SentAtUtc { get; private set; }
}

