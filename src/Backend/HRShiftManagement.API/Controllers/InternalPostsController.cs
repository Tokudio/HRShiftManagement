using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.InternalPosts;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

// US 6.4 - Bang tin noi bo
[ApiController]
[Route("api/internal-posts")]
[Authorize]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class InternalPostsController(
    IInternalPostService service,
    IWebHostEnvironment environment,
    ILogger<InternalPostsController> logger)
    : ControllerBase
{
    private const long MaxImageSize = 5 * 1024 * 1024;

    // ==========================================
    // 1. DANH SACH BAI DANG
    // GET /api/internal-posts
    // ==========================================

    [HttpGet]
    public Task<IActionResult> GetAll(
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20)
    {
        return WithUserAsync(async userId =>
        {
            var posts = await service.GetAllAsync(
                userId, page, pageSize, ct);

            return Ok(posts);
        });
    }

    // ==========================================
    // 2. CHI TIET BAI DANG
    // GET /api/internal-posts/{id}
    // ==========================================

    [HttpGet("{id:guid}")]
    public Task<IActionResult> GetById(
        Guid id,
        CancellationToken ct)
    {
        return WithUserAsync(async userId =>
        {
            var post = await service.GetByIdAsync(
                id, userId, ct);

            if (post == null)
            {
                return NotFound(new
                {
                    message = "Không tìm thấy bài đăng."
                });
            }

            return Ok(post);
        });
    }

    // ==========================================
    // 3. TAO BAI DANG
    // POST /api/internal-posts
    // Manager / Admin
    // ==========================================

    [HttpPost]
    [Authorize(Roles = "Manager,Admin")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6_000_000)]
    public Task<IActionResult> Create(
        [FromForm] CreateInternalPostRequest request,
        CancellationToken ct,
        IFormFile? image = null)
    {
        return WithUserAsync(async userId =>
        {
            string? imagePath = null;

            if (image != null)
            {
                imagePath = await SaveImageAsync(
                    image, ct);
            }

            try
            {
                var post = await service.CreateAsync(
                    userId,
                    request,
                    imagePath,
                    ct);

                return CreatedAtAction(
                    nameof(GetById),
                    new { id = post.Id },
                    post);
            }
            catch
            {
                DeleteManagedImage(imagePath);
                throw;
            }
        });
    }

    // ==========================================
    // 4. CHINH SUA BAI DANG
    // PUT /api/internal-posts/{id}
    // Manager / Admin
    // ==========================================

    [HttpPut("{id:guid}")]
    [Authorize(Roles = "Manager,Admin")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6_000_000)]
    public Task<IActionResult> Update(
        Guid id,
        [FromForm] UpdateInternalPostRequest request,
        CancellationToken ct,
        IFormFile? image = null,
        [FromForm] bool removeImage = false)
    {
        return WithUserAsync(async userId =>
        {
            if (removeImage && image != null)
            {
                return BadRequest(new
                {
                    message =
                        "Không thể vừa xóa vừa thay ảnh."
                });
            }

            // Kiem tra bai dang truoc khi tai anh
            var oldPost = await service.GetByIdAsync(
                id, userId, ct);

            if (oldPost == null)
            {
                return NotFound(new
                {
                    message = "Không tìm thấy bài đăng."
                });
            }

            // Admin duoc sua tat ca
            // Manager chi duoc sua bai cua minh
            if (!User.IsInRole(nameof(UserRole.Admin)) &&
                oldPost.AuthorId != userId)
            {
                return Forbid();
            }

            string? newImagePath = null;

            if (image != null)
            {
                newImagePath = await SaveImageAsync(
                    image, ct);
            }

            try
            {
                var updated = await service.UpdateAsync(
                    id,
                    userId,
                    request,
                    newImagePath,
                    removeImage,
                    ct);

                // Xoa anh cu khi thay hoac bo anh
                if (oldPost.ImageUrl != updated.ImageUrl)
                {
                    DeleteManagedImage(oldPost.ImageUrl);
                }

                return Ok(updated);
            }
            catch
            {
                // Neu cap nhat that bai thi xoa anh moi
                DeleteManagedImage(newImagePath);
                throw;
            }
        });
    }

    // ==========================================
    // 5. XOA BAI DANG
    // DELETE /api/internal-posts/{id}
    // Manager / Admin
    // ==========================================

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = "Manager,Admin")]
    public Task<IActionResult> Delete(
        Guid id,
        CancellationToken ct)
    {
        return WithUserAsync(async userId =>
        {
            var post = await service.GetByIdAsync(
                id, userId, ct);

            if (post == null)
            {
                return NotFound(new
                {
                    message = "Không tìm thấy bài đăng."
                });
            }

            await service.DeleteAsync(
                id, userId, ct);

            // Xoa anh sau khi da xoa bai trong DB
            DeleteManagedImage(post.ImageUrl);

            return NoContent();
        });
    }

    // ==========================================
    // 6. THICH BAI DANG
    // PUT /api/internal-posts/{id}/like
    // ==========================================

    [HttpPut("{id:guid}/like")]
    public Task<IActionResult> Like(
        Guid id,
        CancellationToken ct)
    {
        return WithUserAsync(async userId =>
        {
            var result = await service.SetLikeAsync(
                id,
                userId,
                true,
                ct);

            return Ok(result);
        });
    }

    // ==========================================
    // 7. BO THICH BAI DANG
    // DELETE /api/internal-posts/{id}/like
    // ==========================================

    [HttpDelete("{id:guid}/like")]
    public Task<IActionResult> Unlike(
        Guid id,
        CancellationToken ct)
    {
        return WithUserAsync(async userId =>
        {
            var result = await service.SetLikeAsync(
                id,
                userId,
                false,
                ct);

            return Ok(result);
        });
    }

    // ==========================================
    // 8. LAY USER ID TU JWT VA XU LY LOI
    // ==========================================

    private async Task<IActionResult> WithUserAsync(
        Func<Guid, Task<IActionResult>> action)
    {
        var value = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!Guid.TryParse(value, out var userId) ||
            userId == Guid.Empty)
        {
            return Unauthorized(new
            {
                message =
                    "Không xác định được tài khoản."
            });
        }

        try
        {
            return await action(userId);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
        catch (InvalidDataException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new
            {
                message = ex.Message
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    // ==========================================
    // 9. LUU HINH ANH BAI DANG
    // ==========================================

    private async Task<string> SaveImageAsync(
        IFormFile image,
        CancellationToken ct)
    {
        // Kiem tra dung luong
        if (image.Length == 0 ||
            image.Length > MaxImageSize)
        {
            throw new InvalidDataException(
                "Hình ảnh phải có kích thước tối đa 5MB.");
        }

        // Kiem tra phan mo rong
        var extension = Path.GetExtension(
            image.FileName).ToLowerInvariant();

        if (extension is not
            (".jpg" or ".jpeg" or ".png" or ".webp"))
        {
            throw new InvalidDataException(
                "Chỉ chấp nhận ảnh JPG, PNG hoặc WEBP.");
        }

        // Doc chu ky file
        var header = new byte[12];

        await using (var input = image.OpenReadStream())
        {
            if (image.Length < header.Length)
            {
                throw new InvalidDataException(
                    "File ảnh không hợp lệ.");
            }

            await input.ReadExactlyAsync(
                header.AsMemory(), ct);
        }

        // Kiem tra JPG
        var isJpeg =
            header[0] == 0xFF &&
            header[1] == 0xD8 &&
            header[2] == 0xFF;

        // Kiem tra PNG
        var isPng =
            header[0] == 0x89 &&
            header[1] == 0x50 &&
            header[2] == 0x4E &&
            header[3] == 0x47 &&
            header[4] == 0x0D &&
            header[5] == 0x0A &&
            header[6] == 0x1A &&
            header[7] == 0x0A;

        // Kiem tra WEBP
        var isWebp =
            header[0] == (byte)'R' &&
            header[1] == (byte)'I' &&
            header[2] == (byte)'F' &&
            header[3] == (byte)'F' &&
            header[8] == (byte)'W' &&
            header[9] == (byte)'E' &&
            header[10] == (byte)'B' &&
            header[11] == (byte)'P';

        // Kiem tra dinh dang thuc te
        var valid =
            (extension is ".jpg" or ".jpeg" &&
             image.ContentType == "image/jpeg" &&
             isJpeg) ||

            (extension == ".png" &&
             image.ContentType == "image/png" &&
             isPng) ||

            (extension == ".webp" &&
             image.ContentType == "image/webp" &&
             isWebp);

        if (!valid)
        {
            throw new InvalidDataException(
                "Định dạng hoặc nội dung ảnh không hợp lệ.");
        }

        // Dat ten file ngau nhien
        var safeExtension = extension == ".jpeg"
            ? ".jpg"
            : extension;

        var fileName =
            Guid.NewGuid().ToString("N") + safeExtension;

        // Thu muc wwwroot
        var webRoot = environment.WebRootPath
            ?? Path.Combine(
                environment.ContentRootPath,
                "wwwroot");

        // Thu muc anh bai dang
        var directory = Path.Combine(
            webRoot,
            "uploads",
            "internal-posts");

        Directory.CreateDirectory(directory);

        var fullPath = Path.Combine(
            directory,
            fileName);

        // Luu anh vao o dia
        await using (var output = new FileStream(
            fullPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None))
        {
            await image.CopyToAsync(output, ct);
        }

        // Tra ve duong dan luu Database
        return "/uploads/internal-posts/" + fileName;
    }

    // ==========================================
    // 10. XOA ANH DO UNG DUNG QUAN LY
    // ==========================================

    private void DeleteManagedImage(
        string? imagePath)
    {
        const string prefix =
            "/uploads/internal-posts/";

        if (string.IsNullOrWhiteSpace(imagePath) ||
            !imagePath.StartsWith(
                prefix,
                StringComparison.Ordinal))
        {
            return;
        }

        // Chi chap nhan ten file truc tiep
        var fileName = Path.GetFileName(imagePath);

        if (imagePath != prefix + fileName)
        {
            return;
        }

        var webRoot = environment.WebRootPath
            ?? Path.Combine(
                environment.ContentRootPath,
                "wwwroot");

        var fullPath = Path.Combine(
            webRoot,
            "uploads",
            "internal-posts",
            fileName);

        try
        {
            if (System.IO.File.Exists(fullPath))
            {
                System.IO.File.Delete(fullPath);
            }
        }
        catch (IOException ex)
        {
            logger.LogWarning(
                ex,
                "Could not delete image {ImagePath}",
                imagePath);
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning(
                ex,
                "Could not delete image {ImagePath}",
                imagePath);
        }
    }
}
