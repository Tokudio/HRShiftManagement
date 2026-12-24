namespace HRShiftManagement.Application.DTOs.ShiftChangeRequests;

public sealed record ShiftChangeRequestResponse(
    Guid Id,
    Guid OriginalShiftAssignmentId,
    Guid? ShiftAssignmentId,
    DateOnly WorkDate,
    string ShiftName,
    DateTime ScheduledStartUtc,
    DateTime ScheduledEndUtc,
    string Reason,
    string Status,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string? RejectionReason = null,
    DateTime? ReviewedAtUtc = null,
    Guid? ReviewedByUserId = null);

public sealed record ShiftChangeRequestPage(IReadOnlyList<ShiftChangeRequestResponse> Items, int Page, bool HasMore)
{
    public const int MaxPage = 1_000_000;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}
