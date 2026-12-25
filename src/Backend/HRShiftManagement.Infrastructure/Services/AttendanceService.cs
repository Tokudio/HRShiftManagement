using System.Data;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.Attendance;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class AttendanceService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : IAttendanceService
{
    private const int CheckInLeadMinutes = 30;

    // ==========================================
    // 1. CHECK-IN
    // ==========================================

    public async Task<AttendanceResponse> CheckInAsync(
        Guid userId,
        Guid shiftAssignmentId,
        CancellationToken ct)
    {
        try
        {
            return await CheckInOnceAsync(
                userId, shiftAssignmentId, ct);
        }
        catch (Exception ex)
            when (ex.GetBaseException()
                is SqlException { Number: 1205 })
        {
            // Retry khi SQL Server chon transaction
            // lam deadlock victim.
            return await CheckInOnceAsync(
                userId, shiftAssignmentId, ct);
        }
    }

    private async Task<AttendanceResponse> CheckInOnceAsync(
        Guid userId,
        Guid shiftAssignmentId,
        CancellationToken ct)
    {
        var isolation = db.Database.IsSqlServer()
            ? IsolationLevel.RepeatableRead
            : IsolationLevel.Serializable;

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                isolation, ct);

        // Kiem tra tai khoan Employee dang hoat dong.
        if (!await db.Users.AnyAsync(
            user => user.Id == userId
                && user.Role == UserRole.Employee
                && user.Status == UserStatus.Active,
            ct))
        {
            throw new UnauthorizedAccessException();
        }

        // Kiem tra nhan vien co duoc phan vao ca.
        var assignment = await GetAssignments(userId)
            .SingleOrDefaultAsync(
                item => item.Id == shiftAssignmentId,
                ct)
            ?? throw AssignmentNotFound();

        var ownAttendances = GetAttendances(userId);

        // Ngan Check-in trung cung mot phan cong.
        if (await ownAttendances.AnyAsync(
            item => item.OriginalShiftAssignmentId
                == shiftAssignmentId,
            ct))
        {
            throw AssignmentAlreadyCheckedIn();
        }

        // Khong cho mo nhieu phien cham cong.
        if (await ownAttendances.AnyAsync(
            item => item.CheckedInAtUtc != null && item.CheckedOutAtUtc == null,
            ct))
        {
            throw OpenAttendanceExists();
        }

        // Thoi gian lay tu Backend, khong lay tu client.
        var now = timeProvider.GetUtcNow();

        var (startUtc, endUtc) =
            ShiftScheduleTime.GetScheduledWindow(assignment);

        var checkInOpenUtc = GetCheckInOpenUtc(startUtc);
        if (now.UtcDateTime < checkInOpenUtc)
        {
            throw new AttendanceConflictException(CheckInOpensAt(checkInOpenUtc));
        }

        // DA HET GIO LAM VIEC
        if (now.UtcDateTime >= endUtc)
        {
            throw new AttendanceConflictException(
                $"Ca {assignment.Shift.Name} đã kết thúc. " +
                "Bạn không thể Check-in sau giờ kết thúc.");
        }

        // Ghi nhan Check-in hop le.
        var attendance = new Attendance(
            assignment,
            startUtc,
            endUtc,
            now.UtcDateTime);

        db.Attendances.Add(attendance);

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ViolatesUniqueIndex(
                ex,
                AttendanceConfiguration.AssignmentIndex))
        {
            throw AssignmentAlreadyCheckedIn();
        }
        catch (DbUpdateException ex)
            when (ViolatesUniqueIndex(
                ex,
                AttendanceConfiguration.OpenAttendanceIndex))
        {
            throw OpenAttendanceExists();
        }
        finally
        {
            db.Entry(attendance).State =
                EntityState.Detached;
        }

        return ToResponse(attendance);
    }

    // ==========================================
    // 2. CHECK-OUT
    // ==========================================

    public async Task<AttendanceResponse> CheckOutAsync(
        Guid userId,
        Guid shiftAssignmentId,
        CancellationToken ct)
    {
        var query = GetAttendances(userId)
            .Where(item =>
                item.OriginalShiftAssignmentId
                    == shiftAssignmentId);

        var attendance =
            await query.SingleOrDefaultAsync(ct);

        if (attendance is null)
        {
            if (await GetAssignments(userId).AnyAsync(
                item => item.Id == shiftAssignmentId,
                ct))
            {
                throw new AttendanceConflictException(
                    "Bạn cần Check-in trước khi Check-out.");
            }

            throw AssignmentNotFound();
        }

        if (attendance.CheckedInAtUtc is not { } checkedInAt)
        {
            throw new AttendanceConflictException("Ca làm việc này đã được Quản lý điều chỉnh trạng thái, không thể Check-out.");
        }

        if (attendance.CheckedOutAtUtc is not null)
        {
            throw AlreadyCheckedOut();
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (now < checkedInAt)
        {
            throw new AttendanceConflictException(
                "Thời điểm Check-out không thể " +
                "trước thời điểm Check-in.");
        }

        var minutes =
            (now - checkedInAt).Ticks
            / TimeSpan.TicksPerMinute;

        if (minutes > int.MaxValue)
        {
            throw new AttendanceConflictException(
                "Thời gian làm việc vượt giới hạn lưu trữ.");
        }

        var workingMinutes = (int)minutes;
        var updatedBy = userId.ToString();

        var updated = await query
            .Where(item => item.CheckedOutAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(
                        item => item.CheckedOutAtUtc, now)
                    .SetProperty(
                        item => item.ActualWorkingMinutes,
                        workingMinutes)
                    .SetProperty(
                        item => item.UpdatedAt, now)
                    .SetProperty(
                        item => item.UpdatedBy, updatedBy),
                ct);

        if (updated == 0)
        {
            if (await query.AnyAsync(ct))
            {
                throw AlreadyCheckedOut();
            }

            throw AssignmentNotFound();
        }

        return ToResponse(attendance) with
        {
            CheckedOutAtUtc = AsUtc(now),
            ActualWorkingMinutes = workingMinutes,
            Status = "CheckedOut"
        };
    }

    // ==========================================
    // 3. LAY TRANG THAI CHAM CONG HIEN TAI
    // ==========================================

    public async Task<CurrentAttendanceResponse> GetCurrentAsync(
        Guid userId,
        CancellationToken ct)
    {
        var ownAttendances = GetAttendances(userId);

        var open = await ownAttendances
            .SingleOrDefaultAsync(
                item => item.CheckedInAtUtc != null && item.CheckedOutAtUtc == null,
                ct);

        var openId = open?.Id;

        var lastClosed = await ownAttendances
            .Where(item =>
                item.CheckedOutAtUtc != null &&
                (openId == null || item.Id != openId))
            .OrderByDescending(item =>
                item.CheckedOutAtUtc)
            .ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(ct);

        var eligibleShifts =
            new List<EligibleAttendanceShift>();

        // Thong bao neu khong the Check-in.
        string? checkInNotice = null;
        DateTime? nextTransitionUtc = null;
        var now = timeProvider.GetUtcNow();

        if (open is null)
        {
            var today =
                ShiftScheduleTime.GetLocalDate(now);

            var yesterday = today.AddDays(-1);
            var tomorrow = today.AddDays(1);
            var nextDayStartLimit = TimeOnly.MinValue.AddMinutes(CheckInLeadMinutes);
            nextTransitionUtc = ShiftScheduleTime.GetUtc(tomorrow, TimeOnly.MinValue);

            // Cửa sổ của ca bắt đầu ngay sau nửa đêm có thể mở từ hôm trước.
            var assignments = await GetAssignments(userId)
                .Where(item =>
                    item.WorkDate == today ||
                    (item.WorkDate == yesterday &&
                     item.Shift.EndTime
                        < item.Shift.StartTime) ||
                    (item.WorkDate == tomorrow &&
                     item.Shift.StartTime < nextDayStartLimit))
                .OrderBy(item => item.WorkDate)
                .ThenBy(item => item.Shift.StartTime)
                .ThenBy(item => item.Id)
                .ToListAsync(ct);

            // Lay danh sach ca da Check-in.
            var assignmentIds = assignments
                .Select(item => item.Id)
                .ToArray();

            var checkedAssignmentIds =
                await ownAttendances
                    .Where(item =>
                        assignmentIds.Contains(
                            item.OriginalShiftAssignmentId))
                    .Select(item =>
                        item.OriginalShiftAssignmentId)
                    .ToListAsync(ct);

            var checkedSet =
                checkedAssignmentIds.ToHashSet();

            DateTime? nextOpenUtc = null;

            ShiftAssignment? expiredShift = null;
            DateTime? lastEndUtc = null;

            foreach (var assignment in assignments)
            {
                // Bo qua ca da Check-in.
                if (checkedSet.Contains(assignment.Id))
                {
                    continue;
                }

                var (startUtc, endUtc) =
                    ShiftScheduleTime.GetScheduledWindow(
                        assignment);
                var checkInOpenUtc = GetCheckInOpenUtc(startUtc);

                // Ca dang trong khung gio Check-in.
                if (now.UtcDateTime >= checkInOpenUtc &&
                    now.UtcDateTime < endUtc)
                {
                    eligibleShifts.Add(
                        new EligibleAttendanceShift(
                            assignment.Id,
                            assignment.WorkDate,
                            assignment.Shift.Name,
                            AsUtc(startUtc),
                            AsUtc(endUtc)));

                    if (endUtc < nextTransitionUtc)
                        nextTransitionUtc = endUtc;
                    continue;
                }

                if (now.UtcDateTime < checkInOpenUtc)
                {
                    if (nextOpenUtc is null || checkInOpenUtc < nextOpenUtc)
                        nextOpenUtc = checkInOpenUtc;
                    continue;
                }

                if (lastEndUtc is null || endUtc > lastEndUtc)
                {
                    expiredShift = assignment;
                    lastEndUtc = endUtc;
                }
            }

            if (nextOpenUtc is { } nextOpen && nextOpen < nextTransitionUtc)
                nextTransitionUtc = nextOpen;

            // Chi hien canh bao khi khong co ca hop le.
            if (eligibleShifts.Count == 0)
            {
                if (assignments.Count == 0)
                {
                    checkInNotice =
                        "Bạn chưa được phân công " +
                        "ca làm việc hôm nay.";
                }
                else if (nextOpenUtc is { } opensAt)
                {
                    checkInNotice = CheckInOpensAt(opensAt);
                }
                else if (expiredShift is not null)
                {
                    checkInNotice =
                        $"Ca {expiredShift.Shift.Name} " +
                        "đã kết thúc. " +
                        "Bạn không thể Check-in " +
                        "sau giờ kết thúc.";
                }
                else
                {
                    checkInNotice =
                        "Bạn đã Check-in các ca " +
                        "được phân công. " +
                        "Không thể Check-in lần nữa.";
                }
            }
        }

        return new CurrentAttendanceResponse(
            open is null ? null : ToResponse(open),
            eligibleShifts,
            lastClosed is null
                ? null
                : ToResponse(lastClosed),
            checkInNotice,
            now,
            nextTransitionUtc is { } transition ? AsUtc(transition) : null);
    }

    // ==========================================
    // 4. LICH SU CHAM CONG
    // ==========================================

    public async Task<AttendanceHistoryResponse> GetHistoryAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var items = await GetAttendances(userId)
            .Where(item => item.CheckedInAtUtc != null)
            .OrderByDescending(item =>
                item.CheckedInAtUtc)
            .ThenByDescending(item => item.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = items.Count > pageSize;

        if (hasMore)
        {
            items.RemoveAt(pageSize);
        }

        return new AttendanceHistoryResponse(
            items.Select(ToResponse).ToList(),
            page,
            hasMore);
    }

    // ==========================================
    // 5. HELPER METHODS
    // ==========================================

    private IQueryable<Attendance> GetAttendances(
        Guid userId) =>
        db.Attendances
            .AsNoTracking()
            .Where(item => item.UserId == userId);

    private IQueryable<ShiftAssignment> GetAssignments(
        Guid userId) =>
        db.ShiftAssignments
            .AsNoTracking()
            .Where(item => item.EmployeeId == userId)
            .Include(item => item.Shift);

    private static AttendanceResponse ToResponse(
        Attendance attendance) => new(
            attendance.Id,
            attendance.OriginalShiftAssignmentId,
            attendance.WorkDate,
            attendance.ShiftName,
            AsUtc(attendance.ScheduledStartUtc),
            AsUtc(attendance.ScheduledEndUtc),
            AsUtc(attendance.CheckedInAtUtc ?? attendance.ScheduledStartUtc),
            attendance.CheckedOutAtUtc is DateTime checkedOutAt
                ? AsUtc(checkedOutAt)
                : null,
            attendance.ActualWorkingMinutes,
            attendance.CheckedOutAtUtc is null
                ? "CheckedIn"
                : "CheckedOut");

    private static DateTimeOffset AsUtc(
        DateTime time) =>
        new(time, TimeSpan.Zero);

    private static DateTime GetCheckInOpenUtc(DateTime scheduledStartUtc) =>
        scheduledStartUtc.AddMinutes(-CheckInLeadMinutes);

    private static string CheckInOpensAt(DateTime checkInOpenUtc)
    {
        var local = ShiftScheduleTime.GetLocalTime(checkInOpenUtc);
        var time = local.ToString(local.Second == 0 ? "HH:mm" : "HH:mm:ss");
        return $"Bạn có thể chấm công từ {time} ngày {local:dd/MM/yyyy}.";
    }

    private static bool ViolatesUniqueIndex(
        DbUpdateException ex,
        string indexName) =>
        ex.GetBaseException() is SqlException sql &&
        sql.Errors.Cast<SqlError>().Any(error =>
            error.Number is 2601 or 2627 &&
            error.Message.Contains(
                $"'{indexName}'",
                StringComparison.Ordinal));

    // Khong co quyen truy cap phan cong.
    private static KeyNotFoundException
        AssignmentNotFound() =>
        new(
            "Bạn không được phân công vào ca này " +
            "hoặc phân công đã bị hủy.");

    // Da Check-in ca nay.
    private static AttendanceConflictException
        AssignmentAlreadyCheckedIn() =>
        new("Phân công này đã được Check-in.");

    // Dang co phien cham cong chua dong.
    private static AttendanceConflictException
        OpenAttendanceExists() =>
        new(
            "Bạn đang có một phiên chấm công " +
            "chưa Check-out.");

    // Da Check-out.
    private static AttendanceConflictException
        AlreadyCheckedOut() =>
        new(
            "Phiên chấm công này đã được Check-out.");
}
