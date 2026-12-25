using System.Text.RegularExpressions;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using Microsoft.Extensions.Configuration;

namespace HRShiftManagement.Infrastructure.Services;

public sealed partial class MessageAttachmentStore(IConfiguration configuration) : IMessageAttachmentStore
{
    public const long MaxBytes = Message.MaxAttachmentSizeBytes;

    private sealed record AllowedFileSpec(string CanonicalContentType, bool IsImage, string[] AcceptedContentTypes);

    private static readonly Dictionary<string, AllowedFileSpec> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = new("image/jpeg", true, ["image/jpeg", "image/jpg", "image/pjpeg"]),
        [".jpeg"] = new("image/jpeg", true, ["image/jpeg", "image/jpg", "image/pjpeg"]),
        [".png"] = new("image/png", true, ["image/png"]),
        [".webp"] = new("image/webp", true, ["image/webp"]),
        [".gif"] = new("image/gif", true, ["image/gif"]),
        [".pdf"] = new("application/pdf", false, ["application/pdf", "application/octet-stream"]),
        [".doc"] = new("application/msword", false, ["application/msword", "application/octet-stream", ""]),
        [".docx"] = new(
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            false,
            ["application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/zip", "application/octet-stream", ""]),
        [".xls"] = new("application/vnd.ms-excel", false, ["application/vnd.ms-excel", "application/octet-stream", ""]),
        [".xlsx"] = new(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            false,
            ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/zip", "application/octet-stream", ""]),
        [".txt"] = new("text/plain", false, ["text/plain", "application/octet-stream", ""])
    };

    private readonly string _root = Path.GetFullPath(
        configuration["MessageAttachments:Path"]
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HRShiftManagement",
            "MessageAttachments"));

    public async Task<StoredMessageAttachment> SaveAsync(MessageAttachmentUpload upload, CancellationToken ct)
    {
        if (upload is null || upload.Content is null)
        {
            throw new ArgumentException("Tệp đính kèm không hợp lệ.");
        }

        if (upload.Length <= 0)
        {
            throw new ArgumentException("Tệp đính kèm không được rỗng (0 byte).");
        }

        if (upload.Length > MaxBytes)
        {
            throw new ArgumentException("Tệp đính kèm không được vượt quá 10 MB.");
        }

        var originalName = SanitizeOriginalFileName(upload.FileName);
        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        if (string.IsNullOrEmpty(extension) || !AllowedExtensions.TryGetValue(extension, out var spec))
        {
            throw new ArgumentException(
                "Định dạng tệp không được hỗ trợ. Chỉ chấp nhận hình ảnh (.jpg, .jpeg, .png, .webp, .gif) và tài liệu (.pdf, .doc, .docx, .xls, .xlsx, .txt).");
        }

        var normalizedContentType = NormalizeContentType(upload.ContentType);
        if (!spec.AcceptedContentTypes.Contains(normalizedContentType, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Loại tệp (Content-Type) không hợp lệ hoặc không khớp với phần mở rộng.");
        }

        Directory.CreateDirectory(_root);
        var storedFileName = $"{Guid.NewGuid():N}{extension}";
        var targetPath = ResolveSafePath(storedFileName);
        var tempPath = ResolveSafePath($"{Guid.NewGuid():N}.tmp", allowTemp: true);

        long totalBytes = 0;
        var header = new byte[16];
        var headerRead = 0;

        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = await upload.Content.ReadAsync(buffer, ct)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > MaxBytes)
                    {
                        throw new ArgumentException("Tệp đính kèm không được vượt quá 10 MB.");
                    }

                    if (headerRead < header.Length)
                    {
                        var toCopy = Math.Min(header.Length - headerRead, read);
                        Buffer.BlockCopy(buffer, 0, header, headerRead, toCopy);
                        headerRead += toCopy;
                    }

                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }

            if (totalBytes <= 0)
            {
                throw new ArgumentException("Tệp đính kèm không được rỗng (0 byte).");
            }

            ValidateSignature(extension, header.AsSpan(0, headerRead));

            File.Move(tempPath, targetPath);
            return new StoredMessageAttachment(
                originalName,
                storedFileName,
                spec.CanonicalContentType,
                totalBytes,
                spec.IsImage);
        }
        catch
        {
            SafeDelete(tempPath);
            SafeDelete(targetPath);
            throw;
        }
    }

    public Stream? OpenRead(string storedFileName)
    {
        if (!IsValidStoredFileName(storedFileName))
        {
            return null;
        }

        var fullPath = ResolveSafePath(storedFileName);
        try
        {
            return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void DeleteIfExists(string storedFileName)
    {
        if (!IsValidStoredFileName(storedFileName))
        {
            return;
        }

        var fullPath = ResolveSafePath(storedFileName);
        SafeDelete(fullPath);
    }

    private string ResolveSafePath(string fileName, bool allowTemp = false)
    {
        if (!allowTemp && !IsValidStoredFileName(fileName))
        {
            throw new ArgumentException("Tên tệp lưu trữ không hợp lệ.");
        }

        var fullPath = Path.GetFullPath(Path.Combine(_root, fileName));
        var rootWithSep = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Đường dẫn tệp không hợp lệ.");
        }

        return fullPath;
    }

    private static string SanitizeOriginalFileName(string? rawFileName)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            throw new ArgumentException("Tên tệp đính kèm không hợp lệ.");
        }

        var leaf = rawFileName.Split(['/', '\\']).LastOrDefault()?.Trim() ?? string.Empty;
        leaf = Path.GetFileName(leaf);

        var cleanedChars = leaf
            .Where(c => !char.IsControl(c) && c != '"' && c != '<' && c != '>' && c != '|' && c != '*' && c != '?' && c != ':')
            .ToArray();
        var cleaned = new string(cleanedChars).Trim().Trim('.');

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new ArgumentException("Tên tệp đính kèm không hợp lệ.");
        }

        if (cleaned.Length > Message.OriginalFileNameMaxLength)
        {
            var ext = Path.GetExtension(cleaned);
            var maxBaseLength = Math.Max(1, Message.OriginalFileNameMaxLength - ext.Length);
            var baseName = Path.GetFileNameWithoutExtension(cleaned);
            cleaned = baseName[..Math.Min(baseName.Length, maxBaseLength)] + ext;
        }

        return cleaned;
    }

    private static string NormalizeContentType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var semicolonIndex = raw.IndexOf(';');
        var mime = semicolonIndex >= 0 ? raw[..semicolonIndex] : raw;
        return mime.Trim().ToLowerInvariant();
    }

    private static void ValidateSignature(string extension, ReadOnlySpan<byte> header)
    {
        var valid = extension switch
        {
            ".jpg" or ".jpeg" => header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".png" => header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ".gif" => header.Length >= 6 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8)),
            ".webp" => header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8),
            ".pdf" => header.Length >= 5 && header[..5].SequenceEqual("%PDF-"u8),
            _ => true
        };

        if (!valid)
        {
            throw new ArgumentException("Nội dung tệp không hợp lệ hoặc không khớp với định dạng đã chọn.");
        }
    }

    private static void SafeDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Bỏ qua lỗi dọn tệp tạm để không che khuất lỗi gốc.
        }
    }

    private static bool IsValidStoredFileName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && StoredFileNameRegex().IsMatch(name);

    [GeneratedRegex(@"\A[a-f0-9]{32}\.(jpg|jpeg|png|webp|gif|pdf|doc|docx|xls|xlsx|txt)\z", RegexOptions.CultureInvariant)]
    private static partial Regex StoredFileNameRegex();
}

