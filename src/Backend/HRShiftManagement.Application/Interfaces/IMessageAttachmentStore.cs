namespace HRShiftManagement.Application.Interfaces;

public sealed record MessageAttachmentUpload(
    Stream Content,
    string FileName,
    string ContentType,
    long Length);

public sealed record StoredMessageAttachment(
    string OriginalFileName,
    string StoredFileName,
    string ContentType,
    long FileSizeBytes,
    bool IsImage);

public interface IMessageAttachmentStore
{
    Task<StoredMessageAttachment> SaveAsync(MessageAttachmentUpload upload, CancellationToken ct);
    Stream? OpenRead(string storedFileName);
    void DeleteIfExists(string storedFileName);
}

