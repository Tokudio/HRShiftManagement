using HRShiftManagement.Application.DTOs.InternalPosts;

namespace HRShiftManagement.Application.Interfaces;

// US 6.4 - Service quan ly bang tin noi bo
public interface IInternalPostService
{
    // 1. Lay danh sach bai dang, moi nhat truoc
    Task<IReadOnlyList<InternalPostResponse>> GetAllAsync(
        Guid currentUserId,
        int page,
        int pageSize,
        CancellationToken ct);

    // 2. Xem chi tiet mot bai dang
    Task<InternalPostResponse?> GetByIdAsync(
        Guid postId,
        Guid currentUserId,
        CancellationToken ct);

    // 3. Tao bai dang moi (Manager / Admin)
    Task<InternalPostResponse> CreateAsync(
        Guid currentUserId,
        CreateInternalPostRequest request,
        string? imagePath,
        CancellationToken ct);

    // 4. Chinh sua bai dang (Manager / Admin)
    Task<InternalPostResponse> UpdateAsync(
        Guid postId,
        Guid currentUserId,
        UpdateInternalPostRequest request,
        string? newImagePath,
        bool removeImage,
        CancellationToken ct);

    // 5. Xoa bai dang (Manager / Admin)
    Task DeleteAsync(
        Guid postId,
        Guid currentUserId,
        CancellationToken ct);

    // 6. Thich hoac bo thich bai dang
    Task<InternalPostResponse> SetLikeAsync(
        Guid postId,
        Guid currentUserId,
        bool isLiked,
        CancellationToken ct);
}
