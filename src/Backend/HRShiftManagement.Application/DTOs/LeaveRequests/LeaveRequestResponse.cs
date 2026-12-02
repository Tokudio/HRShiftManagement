namespace HRShiftManagement.Application.DTOs.LeaveRequests;

public sealed record LeaveRequestResponse(
    Guid Id,
    DateTime StartTimeUtc,
    DateTime EndTimeUtc,
    string Reason,
    string Status,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record LeaveRequestPage(IReadOnlyList<LeaveRequestResponse> Items, int Page, bool HasMore)
{
    public const int MaxPage = 1_000_000;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}
