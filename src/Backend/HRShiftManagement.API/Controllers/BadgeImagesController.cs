using HRShiftManagement.Application.DTOs.Achievements;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/badge-images")]
[Authorize(Roles = nameof(UserRole.Admin))]
[AchievementErrors]
public sealed class BadgeImagesController(IBadgeImageStore images) : ControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BadgeImageStore.MaxBytes + 16_384)]
    [RequestFormLimits(MultipartBodyLengthLimit = BadgeImageStore.MaxBytes + 16_384)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken ct)
    {
        if (file.Length <= 0 || file.Length > BadgeImageStore.MaxBytes)
            throw new AchievementException(400, "InvalidBadgeImage", "Chọn một ảnh JPG, PNG hoặc WebP tối đa 2 MiB.");
        using var stream = file.OpenReadStream();
        var imagePath = await images.SaveAsync(stream, ct);
        return CreatedAtAction(nameof(Read), new { imagePath }, new { imagePath });
    }

    [HttpGet("{imagePath}")]
    [AllowAnonymous]
    [ResponseCache(Duration = 86400, Location = ResponseCacheLocation.Any)]
    public IActionResult Read(string imagePath)
    {
        var image = images.Open(imagePath);
        if (image is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return File(image.Value.Stream, image.Value.ContentType);
    }
}
