using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HRShiftManagement.Application.DTOs.LeaveRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HRShiftManagement.API.Controllers;

// US 4.2 - Manager duyet hoac tu choi don nghi phep
// US 6.3 - Xem bao cao cham cong va nghi phep

[ApiController]
[Route("api/manager/leave-requests")]
[Authorize(Roles = nameof(UserRole.Manager))]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ManagerLeaveRequestsController(
    IManagerLeaveRequestService service) : ControllerBase
{
    // ==========================================
    // 1. LAY DANH SACH DON NGHI PHEP
    // US 4.2 VA US 6.3
    // ==========================================

    // GET /api/manager/leave-requests

    // Ho tro:
    // Loc theo nhan vien
    // Loc theo ngay bat dau va ket thuc
    // Phan trang
    // Lay tat ca trang thai don nghi phep

    [HttpGet]
    [ProducesResponseType<ManagerLeaveRequestPage>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetAll(
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery] Guid? employeeId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null)
    {
        try
        {
            var result = await service.GetAllAsync(
                page,
                pageSize,
                ct,
                employeeId,
                fromDate,
                toDate);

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

    // ==========================================
    // 2. LAY DANH SACH DON CHO DUYET
    // ==========================================

    // GET /api/manager/leave-requests/pending

    [HttpGet("pending")]
    [ProducesResponseType<ManagerLeaveRequestPage>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetPending(
        CancellationToken ct,
        [FromQuery, Range(1, 1000000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20)
    {
        try
        {
            var result = await service.GetPendingAsync(
                page,
                pageSize,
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

    // ==========================================
    // 3. PHE DUYET DON NGHI PHEP
    // ==========================================

    // POST /api/manager/leave-requests/{id}/approve

    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType<LeaveDecisionResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Approve(
        Guid id,
        CancellationToken ct)
    {
        return ForManagerAsync(async managerId =>
        {
            var result = await service.ApproveAsync(
                id,
                managerId,
                ct);

            return Ok(result);
        });
    }

    // ==========================================
    // 4. TU CHOI DON NGHI PHEP
    // ==========================================

    // POST /api/manager/leave-requests/{id}/reject

    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType<LeaveDecisionResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Reject(
        Guid id,
        [FromBody] RejectLeaveRequestRequest request,
        CancellationToken ct)
    {
        return ForManagerAsync(async managerId =>
        {
            var reason = request.Reason?.Trim();

            if (string.IsNullOrWhiteSpace(reason))
            {
                return BadRequest(new
                {
                    message = "Vui lòng nhập lý do từ chối."
                });
            }

            var result = await service.RejectAsync(
                id,
                managerId,
                reason,
                ct);

            return Ok(result);
        });
    }

    // ==========================================
    // 5. XAC THUC MANAGER VA XU LY LOI
    // ==========================================

    private async Task<IActionResult> ForManagerAsync(
        Func<Guid, Task<IActionResult>> action)
    {
        var userIdValue = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!Guid.TryParse(userIdValue, out var managerId)
            || managerId == Guid.Empty)
        {
            return Unauthorized(new
            {
                message = "Không xác định được tài khoản Manager."
            });
        }

        try
        {
            return await action(managerId);
        }
        catch (ArgumentException ex)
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
        catch (InvalidOperationException ex)
        {
            return Conflict(new
            {
                message = ex.Message
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}