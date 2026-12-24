namespace HRShiftManagement.Application.DTOs.InternalPosts;

// DTO tra ve thong tin bai dang noi bo
public sealed record InternalPostResponse(
    Guid Id,

    // Tieu de va noi dung
    string Title,
    string Content,

    // Duong dan anh hien thi
    string? ImageUrl,

    // Thong tin nguoi dang
    Guid AuthorId,
    string AuthorName,

    // Thoi gian dang va chinh sua
    DateTime CreatedAt,
    DateTime? UpdatedAt,

    // Thong tin luot thich
    int LikeCount,
    bool IsLiked
);
