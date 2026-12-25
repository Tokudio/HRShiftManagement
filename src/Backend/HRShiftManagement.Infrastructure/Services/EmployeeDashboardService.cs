using HRShiftManagement.Application.DTOs.EmployeeDashboard;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class EmployeeDashboardService(
    ApplicationDbContext db,
    IAchievementService achievementService,
    TimeProvider timeProvider) : IEmployeeDashboardService
{
    private const int MaxUpcomingShifts = 5;
    private const int MaxRecentRequests = 5;
    private const int MaxRecentNotifications = 5;
    private const int MaxRecentPosts = 3;
    private const int PostExcerptMaxLength = 140;

    public async Task<EmployeeDashboardResponse?> GetDashboardAsync(Guid userId, CancellationToken ct)
    {
        if (userId == Guid.Empty)
            return null;

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u =>
                u.Id == userId &&
                u.Role == UserRole.Employee &&
                u.Status == UserStatus.Active, ct);

        if (user is null)
            return null;

        var nowUtcOffset = timeProvider.GetUtcNow().ToUniversalTime();
        var nowUtc = nowUtcOffset.UtcDateTime;
        var todayVn = ShiftScheduleTime.GetLocalDate(nowUtcOffset);
        var monthStart = new DateOnly(todayVn.Year, todayVn.Month, 1);
        var monthEnd = new DateOnly(todayVn.Year, todayVn.Month, DateTime.DaysInMonth(todayVn.Year, todayVn.Month));

        // 1. Thông tin cá nhân (kết hợp Users và EmployeeProfiles nếu đã liên kết)
        var profile = await db.EmployeeProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);

        var profileDto = new EmployeeDashboardProfileDto(
            user.Id,
            !string.IsNullOrWhiteSpace(profile?.FullName) ? profile.FullName : user.FullName,
            user.Email,
            user.Status.ToString(),
            profile is not null,
            string.IsNullOrWhiteSpace(profile?.EmployeeCode) ? null : profile.EmployeeCode,
            string.IsNullOrWhiteSpace(profile?.Department) ? null : profile.Department,
            string.IsNullOrWhiteSpace(profile?.Position) ? null : profile.Position,
            !string.IsNullOrWhiteSpace(profile?.PhoneNumber) ? profile.PhoneNumber : user.PhoneNumber);

        // 2. Lấy phân ca & chấm công trong tháng hiện tại (bao gồm cả hôm nay)
        var monthAssignments = await db.ShiftAssignments.AsNoTracking()
            .Include(a => a.Shift)
            .Where(a => a.EmployeeId == userId && a.WorkDate >= monthStart && a.WorkDate <= monthEnd)
            .ToListAsync(ct);

        var monthAttendances = await db.Attendances.AsNoTracking()
            .Where(a => a.UserId == userId && a.WorkDate >= monthStart && a.WorkDate <= monthEnd)
            .ToListAsync(ct);

        var monthStartUtc = ShiftScheduleTime.GetUtc(monthStart, TimeOnly.MinValue);
        var monthEndExclusiveUtc = ShiftScheduleTime.GetUtc(monthEnd.AddDays(1), TimeOnly.MinValue);

        var approvedLeavesInMonth = await db.LeaveRequests.AsNoTracking()
            .Where(l =>
                l.UserId == userId &&
                l.Status == LeaveRequestStatus.Approved &&
                l.StartTimeUtc < monthEndExclusiveUtc &&
                l.EndTimeUtc > monthStartUtc)
            .Select(l => new { l.StartTimeUtc, l.EndTimeUtc })
            .ToListAsync(ct);

        var attendanceByAssignmentId = monthAttendances.ToDictionary(a => a.OriginalShiftAssignmentId);

        // 2a. Ca làm việc hôm nay (giờ VN)
        var todayAssignments = monthAssignments
            .Where(a => a.WorkDate == todayVn)
            .OrderBy(a => a.Shift.StartTime)
            .ThenBy(a => a.Id)
            .ToList();

        var todayShifts = new List<EmployeeTodayShiftDto>(todayAssignments.Count);
        foreach (var assignment in todayAssignments)
        {
            var (scheduledStartUtc, scheduledEndUtc) = ShiftScheduleTime.GetScheduledWindow(assignment);
            attendanceByAssignmentId.TryGetValue(assignment.Id, out var attendance);

            var (statusCode, statusLabel) = ResolveTodayShiftStatus(
                attendance,
                scheduledStartUtc,
                scheduledEndUtc,
                approvedLeavesInMonth.Any(l => l.StartTimeUtc <= scheduledStartUtc && l.EndTimeUtc >= scheduledEndUtc));

            todayShifts.Add(new EmployeeTodayShiftDto(
                assignment.Id,
                assignment.ShiftId,
                assignment.Shift.Name,
                assignment.WorkDate,
                assignment.Shift.StartTime,
                assignment.Shift.EndTime,
                assignment.Shift.EndTime < assignment.Shift.StartTime,
                ToUtcOffset(scheduledStartUtc),
                ToUtcOffset(scheduledEndUtc),
                statusCode,
                statusLabel,
                attendance?.CheckedInAtUtc is { } ci ? ToUtcOffset(ci) : null,
                attendance?.CheckedOutAtUtc is { } co ? ToUtcOffset(co) : null,
                attendance?.IsPaidLeave ?? false,
                attendance?.AdjustmentReason));
        }

        // 3. Ca làm việc sắp tới (tối đa 5 ca sau hôm nay)
        var upcomingCandidates = await db.ShiftAssignments.AsNoTracking()
            .Include(a => a.Shift)
            .Where(a => a.EmployeeId == userId && a.WorkDate > todayVn)
            .OrderBy(a => a.WorkDate)
            .Take(25)
            .ToListAsync(ct);

        var upcomingShifts = upcomingCandidates
            .OrderBy(a => a.WorkDate)
            .ThenBy(a => a.Shift.StartTime)
            .ThenBy(a => a.Id)
            .Take(MaxUpcomingShifts)
            .Select(a => new EmployeeUpcomingShiftDto(
                a.Id,
                a.ShiftId,
                a.WorkDate,
                GetVietnameseDayOfWeek(a.WorkDate.DayOfWeek),
                a.Shift.Name,
                a.Shift.StartTime,
                a.Shift.EndTime,
                a.Shift.EndTime < a.Shift.StartTime))
            .ToArray();

        // 4. Tổng hợp chấm công tháng hiện tại (đồng bộ với trạng thái mới nhất & công thức làm tròn 0.5h)
        var attendanceSummary = BuildMonthlyAttendanceSummary(
            todayVn.Year,
            todayVn.Month,
            monthAssignments,
            monthAttendances,
            approvedLeavesInMonth.Select(l => (l.StartTimeUtc, l.EndTimeUtc)).ToList(),
            nowUtc);

        // 5. Tổng hợp đơn nghỉ phép & đơn đổi ca
        var leaveRequests = await db.LeaveRequests.AsNoTracking()
            .Where(l => l.UserId == userId)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .ToListAsync(ct);

        var shiftChangeRequests = await db.ShiftChangeRequests.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);

        var leaveCounts = new RequestStatusCountsDto(
            leaveRequests.Count(l => l.Status == LeaveRequestStatus.Pending),
            leaveRequests.Count(l => l.Status == LeaveRequestStatus.Approved),
            leaveRequests.Count(l => l.Status == LeaveRequestStatus.Rejected));

        var shiftChangeCounts = new RequestStatusCountsDto(
            shiftChangeRequests.Count(r => r.Status == ShiftChangeRequestStatus.Pending),
            shiftChangeRequests.Count(r => r.Status == ShiftChangeRequestStatus.Approved),
            shiftChangeRequests.Count(r => r.Status == ShiftChangeRequestStatus.Rejected));

        var recentRequests = leaveRequests.Take(MaxRecentRequests)
            .Select(ToRecentLeaveRequest)
            .Concat(shiftChangeRequests.Take(MaxRecentRequests).Select(ToRecentShiftChangeRequest))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.Id)
            .Take(MaxRecentRequests)
            .ToArray();

        var requestsSummary = new EmployeeRequestsSummaryDto(
            leaveCounts,
            shiftChangeCounts,
            leaveCounts.Pending + shiftChangeCounts.Pending,
            leaveCounts.Approved + shiftChangeCounts.Approved,
            recentRequests);

        // 6. Thông tin liên quan: Thông báo, Thành tích, Tin tức nội bộ
        var unreadNotificationsCount = await db.Notifications.AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, ct);

        var recentNotifications = (await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(MaxRecentNotifications)
            .Select(n => new { n.Id, n.Title, n.Message, n.Type, n.IsRead, n.CreatedAt })
            .ToListAsync(ct))
            .Select(n => new EmployeeDashboardNotificationDto(
                n.Id,
                n.Title,
                n.Message,
                n.Type.ToString(),
                n.IsRead,
                ToUtcOffset(n.CreatedAt)))
            .ToArray();

        var achievementSummary = await achievementService.GetSummaryAsync(userId, ct);
        var achievementDto = new EmployeeDashboardAchievementDto(
            achievementSummary.TotalPoints,
            achievementSummary.BadgeCount,
            achievementSummary.Rank,
            achievementSummary.LatestBadge?.Name,
            achievementSummary.LatestBadge is { } latest ? ToUtcOffset(latest.AwardedAtUtc) : null);

        var recentPostsRaw = await db.InternalPosts.AsNoTracking()
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id)
            .Take(MaxRecentPosts)
            .Select(p => new
            {
                p.Id,
                p.Title,
                p.Content,
                AuthorName = p.Author.FullName,
                p.CreatedAt,
                LikesCount = db.InternalPostLikes.Count(l => l.PostId == p.Id)
            })
            .ToListAsync(ct);

        var recentPosts = recentPostsRaw
            .Select(p => new EmployeeDashboardPostDto(
                p.Id,
                p.Title,
                BuildExcerpt(p.Content),
                p.AuthorName,
                ToUtcOffset(p.CreatedAt),
                p.LikesCount))
            .ToArray();

        var relatedInfo = new EmployeeDashboardRelatedInfoDto(
            unreadNotificationsCount,
            recentNotifications,
            achievementDto,
            recentPosts);

        return new EmployeeDashboardResponse(
            todayVn,
            nowUtcOffset,
            profileDto,
            todayShifts,
            upcomingShifts,
            attendanceSummary,
            requestsSummary,
            relatedInfo);
    }

    private static (string Code, string Label) ResolveTodayShiftStatus(
        Attendance? attendance,
        DateTime scheduledStartUtc,
        DateTime scheduledEndUtc,
        bool coveredByFullApprovedLeave)
    {
        if (attendance is not null)
        {
            if (attendance.AdjustmentStatus == AttendanceAdjustmentStatus.ManualAdjusted)
                return ("ManualAdjusted", "Đã chấm công bù");
            if (attendance.AdjustmentStatus == AttendanceAdjustmentStatus.ExcusedAbsence)
                return ("ExcusedAbsence", attendance.IsPaidLeave ? "Vắng có phép (có lương)" : "Vắng có phép");
            if (attendance.AdjustmentStatus == AttendanceAdjustmentStatus.UnexcusedAbsence)
                return ("UnexcusedAbsence", "Vắng không phép");
            if (attendance.AdjustmentStatus == AttendanceAdjustmentStatus.Cancelled)
                return ("Cancelled", "Hủy ca");

            if (attendance.CheckedInAtUtc.HasValue && attendance.CheckedOutAtUtc.HasValue)
                return ("CheckedOut", "Đã check-out");
            if (attendance.CheckedInAtUtc.HasValue)
                return ("InProgress", "Đang trong ca");
        }

        if (coveredByFullApprovedLeave)
            return ("ExcusedAbsence", "Vắng có phép");

        return ("NotCheckedIn", "Chưa check-in");
    }

    private static EmployeeMonthlyAttendanceSummaryDto BuildMonthlyAttendanceSummary(
        int year,
        int month,
        IReadOnlyList<ShiftAssignment> assignments,
        IReadOnlyList<Attendance> attendances,
        IReadOnlyList<(DateTime StartUtc, DateTime EndUtc)> approvedLeaves,
        DateTime nowUtc)
    {
        var attendanceByAssignmentId = attendances.ToDictionary(a => a.OriginalShiftAssignmentId);
        var handledAssignmentIds = new HashSet<Guid>();

        int validShifts = 0;
        int manualAdjustedShifts = 0;
        int missingCheckInOutShifts = 0;
        int excusedAbsenceShifts = 0;
        int unexcusedAbsenceShifts = 0;
        int cancelledShifts = 0;
        int upcomingOrInProgressShifts = 0;
        long totalValidMinutes = 0;
        decimal totalRoundedHours = 0m;

        void EvaluateShift(
            DateTime scheduledStartUtc,
            DateTime scheduledEndUtc,
            Attendance? attendance)
        {
            if (attendance is not null)
            {
                switch (attendance.AdjustmentStatus)
                {
                    case AttendanceAdjustmentStatus.ManualAdjusted:
                        manualAdjustedShifts++;
                        if (attendance.CheckedInAtUtc is { } mIn && attendance.CheckedOutAtUtc is { } mOut && mOut >= mIn)
                        {
                            var (_, validMins, rounded) = PayrollCalculator.ComputeWorkingTime(scheduledStartUtc, scheduledEndUtc, mIn, mOut);
                            totalValidMinutes += validMins;
                            totalRoundedHours += rounded;
                        }
                        return;

                    case AttendanceAdjustmentStatus.ExcusedAbsence:
                        excusedAbsenceShifts++;
                        if (attendance.IsPaidLeave && scheduledEndUtc > scheduledStartUtc)
                        {
                            var mins = (int)((scheduledEndUtc - scheduledStartUtc).Ticks / TimeSpan.TicksPerMinute);
                            totalValidMinutes += mins;
                            totalRoundedHours += PayrollCalculator.RoundToHalfHour(mins / 60m);
                        }
                        return;

                    case AttendanceAdjustmentStatus.UnexcusedAbsence:
                        unexcusedAbsenceShifts++;
                        return;

                    case AttendanceAdjustmentStatus.Cancelled:
                        cancelledShifts++;
                        return;
                }

                if (attendance.CheckedInAtUtc is { } checkIn && attendance.CheckedOutAtUtc is { } checkOut && checkOut >= checkIn)
                {
                    validShifts++;
                    var (_, validMins, rounded) = PayrollCalculator.ComputeWorkingTime(scheduledStartUtc, scheduledEndUtc, checkIn, checkOut);
                    totalValidMinutes += validMins;
                    totalRoundedHours += rounded;
                    return;
                }

                if (attendance.CheckedInAtUtc.HasValue && !attendance.CheckedOutAtUtc.HasValue)
                {
                    if (nowUtc < scheduledEndUtc)
                        upcomingOrInProgressShifts++;
                    else
                        missingCheckInOutShifts++;
                    return;
                }
            }

            var isFullLeave = approvedLeaves.Any(l => l.StartUtc <= scheduledStartUtc && l.EndUtc >= scheduledEndUtc);
            if (isFullLeave)
            {
                excusedAbsenceShifts++;
                return;
            }

            if (nowUtc < scheduledEndUtc)
                upcomingOrInProgressShifts++;
            else
                missingCheckInOutShifts++;
        }

        foreach (var assignment in assignments)
        {
            handledAssignmentIds.Add(assignment.Id);
            var (startUtc, endUtc) = ShiftScheduleTime.GetScheduledWindow(assignment);
            attendanceByAssignmentId.TryGetValue(assignment.Id, out var attendance);
            EvaluateShift(startUtc, endUtc, attendance);
        }

        // Bảo toàn lịch sử cho bản ghi chấm công mà phân công gốc đã bị gỡ
        foreach (var orphanAttendance in attendances.Where(a => !handledAssignmentIds.Contains(a.OriginalShiftAssignmentId)))
        {
            EvaluateShift(orphanAttendance.ScheduledStartUtc, orphanAttendance.ScheduledEndUtc, orphanAttendance);
        }

        var totalAssigned = assignments.Count + attendances.Count(a => !handledAssignmentIds.Contains(a.OriginalShiftAssignmentId));
        var completedShifts = validShifts + manualAdjustedShifts;

        return new EmployeeMonthlyAttendanceSummaryDto(
            year,
            month,
            totalAssigned,
            completedShifts,
            validShifts,
            manualAdjustedShifts,
            missingCheckInOutShifts,
            excusedAbsenceShifts,
            unexcusedAbsenceShifts,
            cancelledShifts,
            upcomingOrInProgressShifts,
            totalValidMinutes,
            Math.Round(totalValidMinutes / 60m, 2, MidpointRounding.AwayFromZero),
            totalRoundedHours);
    }

    private static EmployeeRecentRequestDto ToRecentLeaveRequest(LeaveRequest leave)
    {
        var startVn = ShiftScheduleTime.GetLocalTime(DateTime.SpecifyKind(leave.StartTimeUtc, DateTimeKind.Utc));
        var endVn = ShiftScheduleTime.GetLocalTime(DateTime.SpecifyKind(leave.EndTimeUtc, DateTimeKind.Utc));
        var period = $"{startVn:dd/MM HH:mm} – {endVn:dd/MM HH:mm}";
        var (status, label) = leave.Status switch
        {
            LeaveRequestStatus.Approved => ("Approved", "Đã duyệt"),
            LeaveRequestStatus.Rejected => ("Rejected", "Từ chối"),
            _ => ("Pending", "Chờ duyệt")
        };

        return new EmployeeRecentRequestDto(
            leave.Id,
            "Leave",
            "Nghỉ phép",
            $"Đơn nghỉ phép ({startVn:dd/MM/yyyy})",
            period,
            leave.Reason,
            status,
            label,
            leave.RejectionReason,
            ToUtcOffset(leave.CreatedAt),
            leave.ReviewedAtUtc is { } rev ? ToUtcOffset(rev) : null);
    }

    private static EmployeeRecentRequestDto ToRecentShiftChangeRequest(ShiftChangeRequest req)
    {
        var startVn = ShiftScheduleTime.GetLocalTime(DateTime.SpecifyKind(req.ScheduledStartUtc, DateTimeKind.Utc));
        var endVn = ShiftScheduleTime.GetLocalTime(DateTime.SpecifyKind(req.ScheduledEndUtc, DateTimeKind.Utc));
        var period = $"{req.WorkDate:dd/MM/yyyy} · {startVn:HH:mm} – {endVn:HH:mm}";
        var (status, label) = req.Status switch
        {
            ShiftChangeRequestStatus.Approved => ("Approved", "Đã duyệt"),
            ShiftChangeRequestStatus.Rejected => ("Rejected", "Từ chối"),
            _ => ("Pending", "Chờ duyệt")
        };

        return new EmployeeRecentRequestDto(
            req.Id,
            "ShiftChange",
            "Đổi ca",
            $"Đổi ca {req.ShiftName}",
            period,
            req.Reason,
            status,
            label,
            req.RejectionReason,
            ToUtcOffset(req.CreatedAt),
            req.ReviewedAtUtc is { } rev ? ToUtcOffset(rev) : null);
    }

    private static string GetVietnameseDayOfWeek(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Thứ Hai",
        DayOfWeek.Tuesday => "Thứ Ba",
        DayOfWeek.Wednesday => "Thứ Tư",
        DayOfWeek.Thursday => "Thứ Năm",
        DayOfWeek.Friday => "Thứ Sáu",
        DayOfWeek.Saturday => "Thứ Bảy",
        DayOfWeek.Sunday => "Chủ Nhật",
        _ => string.Empty
    };

    private static string BuildExcerpt(string content)
    {
        var collapsed = string.Join(' ', content
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Length <= PostExcerptMaxLength)
            return collapsed;
        return collapsed[..(PostExcerptMaxLength - 1)].TrimEnd() + "…";
    }

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero);
}

