namespace HRShiftManagement.Application.DTOs.EmployeeDashboard;

public sealed record EmployeeDashboardResponse(
    DateOnly Today,
    DateTimeOffset GeneratedAtUtc,
    EmployeeDashboardProfileDto Profile,
    IReadOnlyList<EmployeeTodayShiftDto> TodayShifts,
    IReadOnlyList<EmployeeUpcomingShiftDto> UpcomingShifts,
    EmployeeMonthlyAttendanceSummaryDto AttendanceSummary,
    EmployeeRequestsSummaryDto RequestsSummary,
    EmployeeDashboardRelatedInfoDto RelatedInfo);

public sealed record EmployeeDashboardProfileDto(
    Guid UserId,
    string FullName,
    string Email,
    string AccountStatus,
    bool HasEmployeeProfile,
    string? EmployeeCode,
    string? Department,
    string? Position,
    string? PhoneNumber);

public sealed record EmployeeTodayShiftDto(
    Guid ShiftAssignmentId,
    Guid ShiftId,
    string ShiftName,
    DateOnly WorkDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    bool IsOvernight,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    string AttendanceStatusCode,
    string AttendanceStatusLabel,
    DateTimeOffset? CheckedInAtUtc,
    DateTimeOffset? CheckedOutAtUtc,
    bool IsPaidLeave,
    string? AdjustmentReason);

public sealed record EmployeeUpcomingShiftDto(
    Guid ShiftAssignmentId,
    Guid ShiftId,
    DateOnly WorkDate,
    string DayOfWeekLabel,
    string ShiftName,
    TimeOnly StartTime,
    TimeOnly EndTime,
    bool IsOvernight);

public sealed record EmployeeMonthlyAttendanceSummaryDto(
    int Year,
    int Month,
    int TotalAssignedShifts,
    int CompletedShifts,
    int ValidShifts,
    int ManualAdjustedShifts,
    int MissingCheckInOutShifts,
    int ExcusedAbsenceShifts,
    int UnexcusedAbsenceShifts,
    int CancelledShifts,
    int UpcomingOrInProgressShifts,
    long TotalValidWorkingMinutes,
    decimal TotalValidWorkingHours,
    decimal TotalRoundedHours);

public sealed record EmployeeRequestsSummaryDto(
    RequestStatusCountsDto LeaveRequests,
    RequestStatusCountsDto ShiftChangeRequests,
    int TotalPendingRequests,
    int TotalApprovedRequests,
    IReadOnlyList<EmployeeRecentRequestDto> RecentRequests);

public sealed record RequestStatusCountsDto(
    int Pending,
    int Approved,
    int Rejected)
{
    public int Total => Pending + Approved + Rejected;
}

public sealed record EmployeeRecentRequestDto(
    Guid Id,
    string RequestType,
    string RequestTypeLabel,
    string Title,
    string PeriodText,
    string Reason,
    string Status,
    string StatusLabel,
    string? RejectionReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ReviewedAtUtc);

public sealed record EmployeeDashboardRelatedInfoDto(
    int UnreadNotificationsCount,
    IReadOnlyList<EmployeeDashboardNotificationDto> RecentNotifications,
    EmployeeDashboardAchievementDto Achievement,
    IReadOnlyList<EmployeeDashboardPostDto> RecentInternalPosts);

public sealed record EmployeeDashboardNotificationDto(
    Guid Id,
    string Title,
    string Message,
    string Type,
    bool IsRead,
    DateTimeOffset CreatedAtUtc);

public sealed record EmployeeDashboardAchievementDto(
    long TotalPoints,
    int BadgeCount,
    int? CurrentRank,
    string? LatestBadgeName,
    DateTimeOffset? LatestAwardedAtUtc);

public sealed record EmployeeDashboardPostDto(
    Guid Id,
    string Title,
    string Excerpt,
    string AuthorName,
    DateTimeOffset CreatedAtUtc,
    int LikesCount);

