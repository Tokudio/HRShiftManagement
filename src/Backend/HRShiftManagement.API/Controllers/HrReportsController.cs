using HRShiftManagement.Application.DTOs.Reports;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

// US 6.1 - Xem bao cao nhan su

[ApiController]
[Route("api/manager/reports")]
[Authorize(Roles = nameof(UserRole.Manager))]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class HrReportsController(
    IHrReportService service) : ControllerBase
{
    // ==========================================
    // 1. LAY BAO CAO NHAN SU
    // GET /api/manager/reports
    // ==========================================

    [HttpGet]
    [ProducesResponseType<HrReportResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<HrReportResponse>>
        GetReport(
            [FromQuery] HrReportQuery query,
            CancellationToken ct)
    {
        try
        {
            var result = await service.GetReportAsync(
                query,
                ct);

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