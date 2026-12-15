using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/achievements")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AchievementErrors]
public sealed class AchievementsController(IAchievementService service) : ControllerBase
{
    [HttpGet("me")]
    public async Task<IActionResult> MyAwards(CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        AchievementErrorsAttribute.TryUserId(User, out var id) ? Ok(await service.GetMyAwardsAsync(id, page, pageSize, ct)) : Unauthorized();

    [HttpGet("me/summary")]
    public async Task<IActionResult> Summary(CancellationToken ct) =>
        AchievementErrorsAttribute.TryUserId(User, out var id) ? Ok(await service.GetSummaryAsync(id, ct)) : Unauthorized();

    [HttpGet("leaderboard")]
    public async Task<IActionResult> Leaderboard(CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        AchievementErrorsAttribute.TryUserId(User, out var id) ? Ok(await service.GetLeaderboardAsync(id, page, pageSize, ct)) : Unauthorized();
}
