using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HRShiftManagement.API.Controllers;

[ApiController]
[Route("api/payroll")]
[Authorize(Roles = nameof(UserRole.Manager))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PayrollController(IPayrollService payrollService) : ControllerBase
{
    [HttpGet("preview")]
    [ProducesResponseType<PayrollPreviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Preview(
        [FromQuery, BindRequired] DateOnly fromDate,
        [FromQuery, BindRequired] DateOnly toDate,
        CancellationToken ct)
    {
        try
        {
            return Ok(await payrollService.PreviewPayrollAsync(fromDate, toDate, ct));
        }
        catch (PayrollRuleException ex)
        {
            return PayrollError(ex);
        }
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(ConfirmPayrollRequest request, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var managerId))
            return Unauthorized();

        try
        {
            var result = await payrollService.ConfirmAsync(request, managerId, ct);
            return CreatedAtAction(nameof(GetDetail), new { id = result.PayrollId }, result);
        }
        catch (PayrollRuleException ex)
        {
            return PayrollError(ex);
        }
    }

    [HttpGet]
    public async Task<IActionResult> GetHistory(CancellationToken ct,
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null)
    {
        try
        {
            return Ok(await payrollService.GetHistoryAsync(page, pageSize, fromDate, toDate, ct));
        }
        catch (PayrollRuleException ex)
        {
            return PayrollError(ex);
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetDetail(Guid id, CancellationToken ct) =>
        await payrollService.GetDetailAsync(id, ct) is { } result ? Ok(result) : NotFound();

    private ObjectResult PayrollError(PayrollRuleException ex) =>
        StatusCode(ex.StatusCode, new { code = ex.Code, message = ex.Message });
}
