using HRShiftManagement.Application.DTOs.Performance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

// US 5.3 - Theo doi hieu suat nhan vien
[ApiController]
[Route("api/manager/performance")]
[Authorize(Roles = nameof(UserRole.Manager))]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ManagerPerformanceController(
    IManagerPerformanceService service) : ControllerBase
{
    // ==========================================
    // 1. LAY DANH SACH NHAN VIEN
    // GET /api/manager/performance/employees
    // ==========================================

    [HttpGet("employees")]
    [ProducesResponseType<
        IReadOnlyList<PerformanceEmployeeOption>>(
        StatusCodes.Status200OK)]
    public async Task<ActionResult<
        IReadOnlyList<PerformanceEmployeeOption>>>
        GetEmployees(CancellationToken ct)
    {
        var employees =
            await service.GetEmployeesAsync(ct);

        return Ok(employees);
    }

    // ==========================================
    // 2. LAY BAO CAO HIEU SUAT NHAN VIEN
    // GET /api/manager/performance
    // ==========================================

    [HttpGet]
    [ProducesResponseType<ManagerPerformanceResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ManagerPerformanceResponse>>
        GetReport(
            [FromQuery] ManagerPerformanceQuery query,
            CancellationToken ct)
    {
        try
        {
            var result =
                await service.GetReportAsync(query, ct);

            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }
}