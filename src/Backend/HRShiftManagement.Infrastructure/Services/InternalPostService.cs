using HRShiftManagement.Application.DTOs.InternalPosts;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

// US 6.4 - Bang tin noi bo
public sealed class InternalPostService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : IInternalPostService
{
    // ==========================================
    // 1. LAY DANH SACH BAI DANG
    // ==========================================

    public async Task<IReadOnlyList<InternalPostResponse>> GetAllAsync(
        Guid currentUserId,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ArgumentException(
                "Thông số phân trang không hợp lệ.");
        }

        // Chi truy van bang InternalPosts.
        // Khong JOIN User va Like tai day.
        var posts = await db.InternalPosts
            .AsNoTracking()
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return await BuildResponsesAsync(
            posts, currentUserId, ct);
    }

    // ==========================================
    // 2. XEM CHI TIET BAI DANG
    // ==========================================

    public async Task<InternalPostResponse?> GetByIdAsync(
        Guid postId,
        Guid currentUserId,
        CancellationToken ct)
    {
        var post = await db.InternalPosts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.Id == postId, ct);

        if (post == null)
        {
            return null;
        }

        var responses = await BuildResponsesAsync(
            new List<InternalPost> { post },
            currentUserId,
            ct);

        return responses[0];
    }

    // ==========================================
    // 3. TAO BAI DANG MOI
    // ==========================================

    public async Task<InternalPostResponse> CreateAsync(
        Guid currentUserId,
        CreateInternalPostRequest request,
        string? imagePath,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Chi Manager va Admin duoc dang bai.
        await GetEditorRoleAsync(currentUserId, ct);

        var post = new InternalPost(
            currentUserId,
            request.Title,
            request.Content,
            imagePath,
            timeProvider.GetUtcNow().UtcDateTime);

        db.InternalPosts.Add(post);

        await db.SaveChangesAsync(ct);

        return await RequirePostAsync(
            post.Id, currentUserId, ct);
    }

    // ==========================================
    // 4. CHINH SUA BAI DANG
    // ==========================================

    public async Task<InternalPostResponse> UpdateAsync(
        Guid postId,
        Guid currentUserId,
        UpdateInternalPostRequest request,
        string? newImagePath,
        bool removeImage,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = await GetEditorRoleAsync(
            currentUserId, ct);

        var post = await db.InternalPosts
            .SingleOrDefaultAsync(
                p => p.Id == postId, ct)
            ?? throw new KeyNotFoundException(
                "Không tìm thấy bài đăng.");

        // Manager chi sua bai minh dang.
        // Admin duoc sua tat ca.
        EnsureCanModify(
            role, post.AuthorId, currentUserId);

        if (removeImage &&
            !string.IsNullOrWhiteSpace(newImagePath))
        {
            throw new ArgumentException(
                "Không thể vừa xóa vừa thay ảnh.");
        }

        var imagePath = removeImage
            ? null
            : newImagePath ?? post.ImagePath;

        post.Update(
            request.Title,
            request.Content,
            imagePath,
            currentUserId,
            timeProvider.GetUtcNow().UtcDateTime);

        await db.SaveChangesAsync(ct);

        return await RequirePostAsync(
            post.Id, currentUserId, ct);
    }

    // ==========================================
    // 5. XOA BAI DANG
    // ==========================================

    public async Task DeleteAsync(
        Guid postId,
        Guid currentUserId,
        CancellationToken ct)
    {
        var role = await GetEditorRoleAsync(
            currentUserId, ct);

        var post = await db.InternalPosts
            .SingleOrDefaultAsync(
                p => p.Id == postId, ct)
            ?? throw new KeyNotFoundException(
                "Không tìm thấy bài đăng.");

        EnsureCanModify(
            role, post.AuthorId, currentUserId);

        db.InternalPosts.Remove(post);

        // Database tu dong xoa Like theo Cascade.
        await db.SaveChangesAsync(ct);
    }

    // ==========================================
    // 6. THICH / BO THICH BAI DANG
    // ==========================================

    public async Task<InternalPostResponse> SetLikeAsync(
        Guid postId,
        Guid currentUserId,
        bool isLiked,
        CancellationToken ct)
    {
        // Kiem tra tai khoan dang hoat dong.
        var active = await db.Users
            .AsNoTracking()
            .AnyAsync(
                u => u.Id == currentUserId &&
                     u.Status == UserStatus.Active,
                ct);

        if (!active)
        {
            throw new UnauthorizedAccessException(
                "Tài khoản không hợp lệ.");
        }

        // Kiem tra bai dang ton tai.
        var postExists = await db.InternalPosts
            .AnyAsync(p => p.Id == postId, ct);

        if (!postExists)
        {
            throw new KeyNotFoundException(
                "Không tìm thấy bài đăng.");
        }

        if (isLiked)
        {
            // Kiem tra nguoi dung da Like chua.
            var exists = await db.InternalPostLikes
                .AnyAsync(
                    l => l.PostId == postId &&
                         l.UserId == currentUserId,
                    ct);

            if (!exists)
            {
                var like = new InternalPostLike(
                    postId,
                    currentUserId,
                    timeProvider.GetUtcNow().UtcDateTime);

                db.InternalPostLikes.Add(like);

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex)
                    when (ex.GetBaseException()
                        is SqlException
                    { Number: 2601 or 2627 })
                {
                    // Xu ly hai yeu cau Like dong thoi.
                    db.Entry(like).State =
                        EntityState.Detached;
                }
            }
        }
        else
        {
            // Bo Like, khong bao loi neu chua Like.
            await db.InternalPostLikes
                .Where(
                    l => l.PostId == postId &&
                         l.UserId == currentUserId)
                .ExecuteDeleteAsync(ct);
        }

        return await RequirePostAsync(
            postId, currentUserId, ct);
    }

    // ==========================================
    // 7. TAO DTO - KHONG DUNG JOIN PHUC TAP
    // ==========================================

    private async Task<IReadOnlyList<InternalPostResponse>>
        BuildResponsesAsync(
            IReadOnlyList<InternalPost> posts,
            Guid currentUserId,
            CancellationToken ct)
    {
        if (posts.Count == 0)
        {
            return Array.Empty<InternalPostResponse>();
        }

        // Lay ID cac bai dang.
        var postIds = posts
            .Select(p => p.Id)
            .ToArray();

        // Lay ID cac tac gia.
        var authorIds = posts
            .Select(p => p.AuthorId)
            .Distinct()
            .ToArray();

        // Truy van 1: Lay ten tac gia.
        var authors = await db.Users
            .AsNoTracking()
            .Where(u => authorIds.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.FullName
            })
            .ToDictionaryAsync(
                u => u.Id,
                u => u.FullName,
                ct);

        // Truy van 2: Dem luot Like theo bai dang.
        var likeCounts = await db.InternalPostLikes
            .AsNoTracking()
            .Where(l => postIds.Contains(l.PostId))
            .GroupBy(l => l.PostId)
            .Select(g => new
            {
                PostId = g.Key,
                Count = g.Count()
            })
            .ToDictionaryAsync(
                x => x.PostId,
                x => x.Count,
                ct);

        // Truy van 3: Kiem tra nguoi hien tai
        // da Like nhung bai nao.
        var likedPostIds = await db.InternalPostLikes
            .AsNoTracking()
            .Where(l =>
                postIds.Contains(l.PostId) &&
                l.UserId == currentUserId)
            .Select(l => l.PostId)
            .ToListAsync(ct);

        var likedSet = likedPostIds.ToHashSet();

        // Ghep du lieu trong C#.
        // Khong yeu cau EF dich JOIN phuc tap.
        var responses = posts
            .Select(p => new InternalPostResponse(
                p.Id,
                p.Title,
                p.Content,
                p.ImagePath,
                p.AuthorId,

                authors.TryGetValue(
                    p.AuthorId, out var authorName)
                    ? authorName
                    : "Người dùng không tồn tại",

                // Chuan hoa thoi gian UTC khi tra ve Frontend
                DateTime.SpecifyKind(
                    p.CreatedAt,
                    DateTimeKind.Utc),

                p.UpdatedAt.HasValue
                    ? DateTime.SpecifyKind(
                        p.UpdatedAt.Value,
                        DateTimeKind.Utc)
                    : null,

                likeCounts.TryGetValue(
                    p.Id, out var likeCount)
                    ? likeCount
                    : 0,

                likedSet.Contains(p.Id)
            ))
            .ToList();

        return responses;
    }

    // ==========================================
    // 8. LAY BAI DANG HOAC BAO KHONG TON TAI
    // ==========================================

    private async Task<InternalPostResponse> RequirePostAsync(
        Guid postId,
        Guid currentUserId,
        CancellationToken ct)
    {
        return await GetByIdAsync(
            postId, currentUserId, ct)
            ?? throw new KeyNotFoundException(
                "Không tìm thấy bài đăng.");
    }

    // ==========================================
    // 9. KIEM TRA QUYEN MANAGER / ADMIN
    // ==========================================

    private async Task<UserRole> GetEditorRoleAsync(
        Guid currentUserId,
        CancellationToken ct)
    {
        var role = await db.Users
            .AsNoTracking()
            .Where(u =>
                u.Id == currentUserId &&
                u.Status == UserStatus.Active)
            .Select(u => (UserRole?)u.Role)
            .SingleOrDefaultAsync(ct);

        if (role != UserRole.Manager &&
            role != UserRole.Admin)
        {
            throw new UnauthorizedAccessException(
                "Bạn không có quyền quản lý bài đăng.");
        }

        return role.Value;
    }

    // ==========================================
    // 10. KIEM TRA QUYEN SUA / XOA
    // ==========================================

    private static void EnsureCanModify(
        UserRole role,
        Guid authorId,
        Guid currentUserId)
    {
        // Admin duoc quan ly tat ca.
        if (role == UserRole.Admin)
        {
            return;
        }

        // Manager chi quan ly bai cua minh.
        if (role == UserRole.Manager &&
            authorId == currentUserId)
        {
            return;
        }

        throw new UnauthorizedAccessException(
            "Bạn không có quyền sửa hoặc xóa bài này.");
    }
}
