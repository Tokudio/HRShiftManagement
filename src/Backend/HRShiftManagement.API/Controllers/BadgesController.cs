using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.Achievements;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/badges")]
[Authorize(Roles = nameof(UserRole.Admin))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AchievementErrors]
public sealed class BadgesController(IAchievementService service) : ControllerBase
{
    [HttpGet]
    public Task<AchievementPage<BadgeView>> List(CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        service.ListBadgesAsync(page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<BadgeView> Get(Guid id, CancellationToken ct) => service.GetBadgeAsync(id, ct);

    [HttpPost]
    public async Task<IActionResult> Create(SaveBadgeRequest request, CancellationToken ct)
    {
        if (!AchievementErrorsAttribute.TryUserId(User, out var actor)) return Unauthorized();
        var badge = await service.SaveBadgeAsync(null, request, actor, ct);
        return CreatedAtAction(nameof(Get), new { id = badge.Id }, badge);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, SaveBadgeRequest request, CancellationToken ct) =>
        AchievementErrorsAttribute.TryUserId(User, out var actor) ? Ok(await service.SaveBadgeAsync(id, request, actor, ct)) : Unauthorized();

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        AchievementErrorsAttribute.TryUserId(User, out var actor) ? Ok(await service.RemoveBadgeAsync(id, actor, ct)) : Unauthorized();

    [HttpPost("{id:guid}/award")]
    public async Task<IActionResult> Award(Guid id, AwardBadgeRequest request, CancellationToken ct) =>
        AchievementErrorsAttribute.TryUserId(User, out var actor)
            ? StatusCode(StatusCodes.Status201Created, await service.AwardAsync(id, request.UserId, actor, ct))
            : Unauthorized();

    [HttpGet("{id:guid}/awards")]
    public Task<AchievementPage<AdminAwardView>> Awards(Guid id, CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        service.ListAwardsAsync(id, page, pageSize, ct);

    [HttpGet("eligible-employees")]
    public Task<AchievementPage<EmployeeOption>> Employees(CancellationToken ct, [FromQuery, MaxLength(120)] string? search,
        [FromQuery, Range(1, 1_000_000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        service.FindEmployeesAsync(search, page, pageSize, ct);
}

[AttributeUsage(AttributeTargets.Class)]
internal sealed class AchievementErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is AchievementException error)
        {
            context.Result = new ObjectResult(new { code = error.Code, message = error.Message }) { StatusCode = error.Status };
            context.ExceptionHandled = true;
        }
    }

    internal static bool TryUserId(ClaimsPrincipal principal, out Guid id) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out id) && id != Guid.Empty;
}
