using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

/// <summary>
/// Tin nhắn trong một cuộc hội thoại hỗ trợ Nhân viên - Quản lý / Admin (hỗ trợ văn bản và tệp đính kèm).
/// </summary>
public sealed class Message : BaseEntity
{
    public const int ContentMaxLength = 5000;
    public const int OriginalFileNameMaxLength = 255;
    public const int StoredFileNameMaxLength = 100;
    public const int ContentTypeMaxLength = 150;
    public const long MaxAttachmentSizeBytes = 10 * 1024 * 1024;

    private Message() { }

    public Message(
        Guid conversationId,
        Guid senderId,
        string? content,
        DateTime sentAtUtc,
        string? originalFileName = null,
        string? storedFileName = null,
        string? contentType = null,
        long? fileSizeBytes = null,
        bool? isImage = null)
    {
        if (conversationId == Guid.Empty)
        {
            throw new ArgumentException("Mã cuộc hội thoại không hợp lệ.", nameof(conversationId));
        }

        if (senderId == Guid.Empty)
        {
            throw new ArgumentException("Mã người gửi không hợp lệ.", nameof(senderId));
        }

        var trimmed = content?.Trim() ?? string.Empty;
        if (trimmed.Length > ContentMaxLength)
        {
            throw new ArgumentException(
                $"Nội dung tin nhắn không được vượt quá {ContentMaxLength} ký tự.",
                nameof(content));
        }

        var hasAnyAttachmentField =
            !string.IsNullOrWhiteSpace(originalFileName)
            || !string.IsNullOrWhiteSpace(storedFileName)
            || !string.IsNullOrWhiteSpace(contentType)
            || fileSizeBytes.HasValue
            || isImage.HasValue;

        if (!hasAnyAttachmentField)
        {
            if (string.IsNullOrEmpty(trimmed))
            {
                throw new ArgumentException(
                    "Vui lòng nhập nội dung tin nhắn hoặc chọn tệp đính kèm.",
                    nameof(content));
            }
        }
        else
        {
            var trimmedOriginal = originalFileName?.Trim();
            var trimmedStored = storedFileName?.Trim();
            var trimmedContentType = contentType?.Trim();

            if (string.IsNullOrWhiteSpace(trimmedOriginal) || trimmedOriginal.Length > OriginalFileNameMaxLength)
            {
                throw new ArgumentException("Tên tệp đính kèm không hợp lệ.", nameof(originalFileName));
            }

            if (string.IsNullOrWhiteSpace(trimmedStored) || trimmedStored.Length > StoredFileNameMaxLength)
            {
                throw new ArgumentException("Tên tệp lưu trữ không hợp lệ.", nameof(storedFileName));
            }

            if (string.IsNullOrWhiteSpace(trimmedContentType) || trimmedContentType.Length > ContentTypeMaxLength)
            {
                throw new ArgumentException("Loại nội dung tệp đính kèm không hợp lệ.", nameof(contentType));
            }

            if (!fileSizeBytes.HasValue || fileSizeBytes.Value <= 0 || fileSizeBytes.Value > MaxAttachmentSizeBytes)
            {
                throw new ArgumentException("Dung lượng tệp đính kèm không hợp lệ (tối đa 10 MB).", nameof(fileSizeBytes));
            }

            if (!isImage.HasValue)
            {
                throw new ArgumentException("Thông tin phân loại tệp đính kèm không hợp lệ.", nameof(isImage));
            }

            OriginalFileName = trimmedOriginal;
            StoredFileName = trimmedStored;
            ContentType = trimmedContentType;
            FileSizeBytes = fileSizeBytes.Value;
            IsImage = isImage.Value;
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

    public string? OriginalFileName { get; private set; }
    public string? StoredFileName { get; private set; }
    public string? ContentType { get; private set; }
    public long? FileSizeBytes { get; private set; }
    public bool? IsImage { get; private set; }

    public bool HasAttachment => !string.IsNullOrEmpty(StoredFileName);
}

