using System.ComponentModel.DataAnnotations;
using HRShiftManagement.Domain.Entities;

namespace HRShiftManagement.Application.DTOs.ShiftChangeRequests;

public sealed record ManagerShiftChangeRequestItem(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    Guid OriginalShiftAssignmentId,
    Guid? ShiftAssignmentId,
    DateOnly WorkDate,
    string ShiftName,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    string Reason,
    string Status,
    string? RejectionReason,
    DateTimeOffset? ReviewedAtUtc,
    Guid? ReviewedByUserId,
    DateTimeOffset CreatedAtUtc);

public sealed record ManagerShiftChangeRequestPage(
    IReadOnlyList<ManagerShiftChangeRequestItem> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasNextPage);

public sealed class ApproveShiftChangeRequest
{
    public Guid? NewShiftId { get; set; }
    public DateOnly? NewWorkDate { get; set; }
}

public sealed class RejectShiftChangeRequest
{
    [Required(ErrorMessage = "Vui lòng nhập lý do từ chối.")]
    [StringLength(ShiftChangeRequest.ReasonMaxLength, ErrorMessage = "Lý do từ chối không được vượt quá 1000 ký tự.")]
    public string Reason { get; set; } = string.Empty;
}

public sealed record ShiftChangeDecisionResponse(
    Guid Id,
    string Status,
    string? RejectionReason,
    DateTimeOffset? ReviewedAtUtc,
    Guid? ReviewedByUserId,
    Guid? NewShiftAssignmentId,
    string? NewShiftName,
    DateOnly? NewWorkDate);

