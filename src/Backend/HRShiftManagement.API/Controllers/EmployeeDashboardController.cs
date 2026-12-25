using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/employee/dashboard")]
[Authorize(Roles = nameof(UserRole.Employee))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EmployeeDashboardController(IEmployeeDashboardService dashboardService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetDashboard(CancellationToken ct)
    {
        var userIdValue =
            User.FindFirstValue(ClaimTypes.NameIdentifier) ??
            User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (!Guid.TryParse(userIdValue, out var userId))
        {
            return Unauthorized(new { message = "Không xác định được tài khoản nhân viên đang đăng nhập." });
        }

        var result = await dashboardService.GetDashboardAsync(userId, ct);
        if (result is null)
        {
            return Unauthorized(new { message = "Tài khoản nhân viên không hợp lệ hoặc đã bị khóa." });
        }

        return Ok(result);
    }
}

