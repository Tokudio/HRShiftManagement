using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

// US 6.4 - Bang tin noi bo
public sealed class InternalPost : BaseEntity
{
    public const int TitleMaxLength = 200;
    public const int ContentMaxLength = 10000;
    public const int ImagePathMaxLength = 500;

    // Constructor cho Entity Framework Core
    private InternalPost() { }

    // Tao bai dang moi
    public InternalPost(
        Guid authorId,
        string title,
        string content,
        string? imagePath,
        DateTime createdAtUtc)
    {
        if (authorId == Guid.Empty)
            throw new ArgumentException(
                "Nguoi dang khong hop le.");

        Id = Guid.NewGuid();
        AuthorId = authorId;

        SetContent(title, content, imagePath);

        CreatedAt = createdAtUtc;
        CreatedBy = authorId.ToString();
    }

    // Tieu de bai dang
    public string Title { get; private set; }
        = string.Empty;

    // Noi dung bai dang
    public string Content { get; private set; }
        = string.Empty;

    // Duong dan hinh anh (co the null)
    public string? ImagePath { get; private set; }

    // Nguoi dang
    public Guid AuthorId { get; private set; }

    public User Author { get; private set; } = null!;

    // Chinh sua bai dang
    public void Update(
        string title,
        string content,
        string? imagePath,
        Guid editorId,
        DateTime updatedAtUtc)
    {
        if (editorId == Guid.Empty)
            throw new ArgumentException(
                "Nguoi chinh sua khong hop le.");

        SetContent(title, content, imagePath);

        UpdatedAt = updatedAtUtc;
        UpdatedBy = editorId.ToString();
    }

    // Kiem tra du lieu
    private void SetContent(
        string title,
        string content,
        string? imagePath)
    {
        title = title?.Trim() ?? string.Empty;
        content = content?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException(
                "Vui long nhap tieu de bai dang.");

        if (title.Length > TitleMaxLength)
            throw new ArgumentException(
                "Tieu de khong duoc qua 200 ky tu.");

        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException(
                "Vui long nhap noi dung bai dang.");

        if (content.Length > ContentMaxLength)
            throw new ArgumentException(
                "Noi dung khong duoc qua 10000 ky tu.");

        if (imagePath?.Length > ImagePathMaxLength)
            throw new ArgumentException(
                "Duong dan hinh anh qua dai.");

        Title = title;
        Content = content;
        ImagePath = imagePath;
    }
}
