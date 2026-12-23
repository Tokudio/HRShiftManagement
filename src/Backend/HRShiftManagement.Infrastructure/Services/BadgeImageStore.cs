using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HRShiftManagement.Application.DTOs.Achievements;
using HRShiftManagement.Application.Interfaces;
using Microsoft.Extensions.Configuration;

namespace HRShiftManagement.Infrastructure.Services;

public sealed partial class BadgeImageStore(IConfiguration configuration) : IBadgeImageStore
{
    public const int MaxBytes = 2 * 1024 * 1024;

    private readonly string root = Path.GetFullPath(configuration["BadgeImages:Path"] ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HRShiftManagement", "BadgeImages"));

    public bool Exists(string imagePath) => IsImageKey(imagePath) && File.Exists(Path.Combine(root, imagePath));

    public (Stream Stream, string ContentType)? Open(string imagePath)
    {
        if (!IsImageKey(imagePath)) return null;
        try
        {
            var type = Path.GetExtension(imagePath) switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };
            return (new FileStream(Path.Combine(root, imagePath), FileMode.Open, FileAccess.Read, FileShare.Read), type);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public async Task<string> SaveAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var block = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(block, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                throw new AchievementException(400, "BadgeImageTooLarge", "Ảnh huy hiệu tối đa 2 MiB.");
            buffer.Write(block, 0, read);
        }

        var bytes = buffer.ToArray();
        var extension = Extension(bytes);
        var key = Convert.ToHexStringLower(SHA256.HashData(bytes)) + extension;
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, key);
        if (File.Exists(path)) return key;

        // Công bố file hoàn chỉnh bằng đổi tên trong cùng thư mục.
        var temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return key;
    }

    private static string Extension(ReadOnlySpan<byte> bytes)
    {
        if (IsPng(bytes)) return ".png";
        if (bytes.Length >= 20 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) &&
            (bytes[12..16].SequenceEqual("VP8 "u8) || bytes[12..16].SequenceEqual("VP8L"u8) || bytes[12..16].SequenceEqual("VP8X"u8)) &&
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..8]) == bytes.Length - 8) return ".webp";
        if (IsJpeg(bytes)) return ".jpg";

        throw new AchievementException(400, "InvalidBadgeImage", "Ảnh phải là tệp JPG, PNG hoặc WebP hợp lệ.");
    }

    private static bool IsPng(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 45 || !bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[8..12]) != 13 || !bytes[12..16].SequenceEqual("IHDR"u8))
            return false;

        var hasImageData = false;
        var offset = 8;
        while (bytes.Length - offset >= 12)
        {
            var chunk = bytes[offset..];
            var length = BinaryPrimitives.ReadUInt32BigEndian(chunk[..4]);
            if (length > chunk.Length - 12) return false;
            if (chunk[4..8].SequenceEqual("IDAT"u8) && length > 0) hasImageData = true;
            if (chunk[4..8].SequenceEqual("IEND"u8)) return hasImageData && length == 0 && chunk.Length == 12;
            offset += (int)length + 12;
        }
        return false;
    }

    private static bool IsJpeg(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16 || bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[^2] != 0xff || bytes[^1] != 0xd9)
            return false;

        var frame = false;
        var offset = 2;
        while (offset + 4 < bytes.Length && bytes[offset++] == 0xff)
        {
            while (offset < bytes.Length && bytes[offset] == 0xff) offset++;
            if (offset + 2 >= bytes.Length) return false;
            var marker = bytes[offset++];
            var segment = BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]);
            if (segment < 2 || segment > bytes.Length - offset - 2) return false;
            if (marker == 0xda) return frame && segment >= 6 && bytes.Length > offset + segment + 2;
            if (marker is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc))
                frame = segment >= 8;
            offset += segment;
        }
        return false;
    }

    private static bool IsImageKey(string? key) => key is not null && ImageKey().IsMatch(key);

    [GeneratedRegex(@"\A[a-f0-9]{64}\.(png|jpg|webp)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ImageKey();
}
