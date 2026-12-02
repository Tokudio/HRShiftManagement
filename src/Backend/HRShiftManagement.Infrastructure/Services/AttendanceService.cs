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

public sealed class AttendanceService(ApplicationDbContext db, TimeProvider timeProvider) : IAttendanceService
{
    private static readonly TimeZoneInfo ScheduleTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public async Task<AttendanceResponse> CheckInAsync(Guid userId, Guid shiftAssignmentId, CancellationToken ct)
    {
        try
        {
            return await CheckInOnceAsync(userId, shiftAssignmentId, ct);
        }
        catch (Exception ex) when (ex.GetBaseException() is SqlException { Number: 1205 })
        {
            // SQL Server đã rollback transaction bị chọn làm deadlock victim.
            return await CheckInOnceAsync(userId, shiftAssignmentId, ct);
        }
    }

    private async Task<AttendanceResponse> CheckInOnceAsync(Guid userId, Guid shiftAssignmentId, CancellationToken ct)
    {
        // Giữ nhất quán tài khoản, phân công và mẫu ca đã đọc đến lúc lưu snapshot.
        // Hai unique index xử lý các bản ghi Attendance được tạo đồng thời.
        var isolation = db.Database.IsSqlServer() ? IsolationLevel.RepeatableRead : IsolationLevel.Serializable;
        await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);

        if (!await db.Users.AnyAsync(user =>
                user.Id == userId && user.Role == UserRole.Employee && user.Status == UserStatus.Active, ct))
            throw new UnauthorizedAccessException();

        var assignment = await GetAssignments(userId)
            .SingleOrDefaultAsync(item => item.Id == shiftAssignmentId, ct)
            ?? throw AssignmentNotFound();

        var ownAttendances = GetAttendances(userId);
        if (await ownAttendances.AnyAsync(item => item.OriginalShiftAssignmentId == shiftAssignmentId, ct))
            throw AssignmentAlreadyCheckedIn();

        if (await ownAttendances.AnyAsync(item => item.CheckedOutAtUtc == null, ct))
            throw OpenAttendanceExists();

        var now = timeProvider.GetUtcNow();
        var today = GetLocalDate(now);
        if (assignment.WorkDate > today || assignment.WorkDate.DayNumber < today.DayNumber - 1)
            throw OutsideCheckInWindow();

        var (startUtc, endUtc) = GetScheduledWindow(assignment);
        if (now.UtcDateTime < startUtc || now.UtcDateTime >= endUtc)
            throw OutsideCheckInWindow();

        var attendance = new Attendance(assignment, startUtc, endUtc, now.UtcDateTime);
        db.Attendances.Add(attendance);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ViolatesUniqueIndex(ex, AttendanceConfiguration.AssignmentIndex))
        {
            throw AssignmentAlreadyCheckedIn();
        }
        catch (DbUpdateException ex) when (ViolatesUniqueIndex(ex, AttendanceConfiguration.OpenAttendanceIndex))
        {
            throw OpenAttendanceExists();
        }
        finally
        {
            // Các truy vấn Attendance đọc trực tiếp database, kể cả sau khi ExecuteUpdate.
            db.Entry(attendance).State = EntityState.Detached;
        }

        return ToResponse(attendance);
    }

    public async Task<AttendanceResponse> CheckOutAsync(Guid userId, Guid shiftAssignmentId, CancellationToken ct)
    {
        var query = GetAttendances(userId).Where(item => item.OriginalShiftAssignmentId == shiftAssignmentId);
        var attendance = await query.SingleOrDefaultAsync(ct);
        if (attendance is null)
        {
            if (await GetAssignments(userId).AnyAsync(item => item.Id == shiftAssignmentId, ct))
                throw new AttendanceConflictException("Bạn cần Check-in trước khi Check-out.");

            throw AssignmentNotFound();
        }

        if (attendance.CheckedOutAtUtc is not null)
            throw AlreadyCheckedOut();

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (now < attendance.CheckedInAtUtc)
            throw new AttendanceConflictException("Thời điểm Check-out không thể trước thời điểm Check-in.");

        var minutes = (now - attendance.CheckedInAtUtc).Ticks / TimeSpan.TicksPerMinute;
        if (minutes > int.MaxValue)
            throw new AttendanceConflictException("Thời gian làm việc vượt giới hạn lưu trữ.");

        var workingMinutes = (int)minutes;
        var updatedBy = userId.ToString();

        // ExecuteUpdate bỏ qua Change Tracker. Giá trị audit được ghi trong cùng câu lệnh.
        var updated = await query.Where(item => item.CheckedOutAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.CheckedOutAtUtc, now)
                .SetProperty(item => item.ActualWorkingMinutes, workingMinutes)
                .SetProperty(item => item.UpdatedAt, now)
                .SetProperty(item => item.UpdatedBy, updatedBy), ct);

        if (updated == 0)
        {
            if (await query.AnyAsync(ct))
                throw AlreadyCheckedOut();

            throw AssignmentNotFound();
        }

        return ToResponse(attendance) with
        {
            CheckedOutAtUtc = AsUtc(now),
            ActualWorkingMinutes = workingMinutes,
            Status = "CheckedOut"
        };
    }

    public async Task<CurrentAttendanceResponse> GetCurrentAsync(Guid userId, CancellationToken ct)
    {
        var ownAttendances = GetAttendances(userId);
        var open = await ownAttendances.SingleOrDefaultAsync(item => item.CheckedOutAtUtc == null, ct);
        var openId = open?.Id;
        var lastClosed = await ownAttendances
            .Where(item => item.CheckedOutAtUtc != null && (openId == null || item.Id != openId))
            .OrderByDescending(item => item.CheckedOutAtUtc)
            .ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(ct);

        var eligibleShifts = new List<EligibleAttendanceShift>();
        if (open is null)
        {
            var now = timeProvider.GetUtcNow();
            var today = GetLocalDate(now);
            var yesterday = today.AddDays(-1);
            var assignments = await GetAssignments(userId)
                .Where(item => item.WorkDate == today ||
                    (item.WorkDate == yesterday && item.Shift.EndTime < item.Shift.StartTime))
                .Where(item => !ownAttendances.Any(attendance => attendance.OriginalShiftAssignmentId == item.Id))
                .OrderBy(item => item.WorkDate)
                .ThenBy(item => item.Shift.StartTime)
                .ThenBy(item => item.Id)
                .ToListAsync(ct);

            foreach (var assignment in assignments)
            {
                var (startUtc, endUtc) = GetScheduledWindow(assignment);
                if (now.UtcDateTime >= startUtc && now.UtcDateTime < endUtc)
                    eligibleShifts.Add(new EligibleAttendanceShift(
                        assignment.Id, assignment.WorkDate, assignment.Shift.Name, AsUtc(startUtc), AsUtc(endUtc)));
            }
        }

        return new CurrentAttendanceResponse(
            open is null ? null : ToResponse(open),
            eligibleShifts,
            lastClosed is null ? null : ToResponse(lastClosed));
    }

    public async Task<AttendanceHistoryResponse> GetHistoryAsync(
        Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var items = await GetAttendances(userId)
            .OrderByDescending(item => item.CheckedInAtUtc)
            .ThenByDescending(item => item.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = items.Count > pageSize;
        if (hasMore)
            items.RemoveAt(pageSize);

        return new AttendanceHistoryResponse(items.Select(ToResponse).ToList(), page, hasMore);
    }

    private IQueryable<Attendance> GetAttendances(Guid userId) =>
        db.Attendances.AsNoTracking().Where(item => item.UserId == userId);

    private IQueryable<ShiftAssignment> GetAssignments(Guid userId) =>
        db.ShiftAssignments.AsNoTracking().Where(item => item.EmployeeId == userId).Include(item => item.Shift);

    private static DateOnly GetLocalDate(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, ScheduleTimeZone).DateTime);

    private static (DateTime StartUtc, DateTime EndUtc) GetScheduledWindow(ShiftAssignment assignment)
    {
        var shift = assignment.Shift;
        var endDate = shift.EndTime < shift.StartTime ? assignment.WorkDate.AddDays(1) : assignment.WorkDate;
        return (
            TimeZoneInfo.ConvertTimeToUtc(assignment.WorkDate.ToDateTime(shift.StartTime), ScheduleTimeZone),
            TimeZoneInfo.ConvertTimeToUtc(endDate.ToDateTime(shift.EndTime), ScheduleTimeZone));
    }

    private static AttendanceResponse ToResponse(Attendance attendance) => new(
        attendance.Id,
        attendance.OriginalShiftAssignmentId,
        attendance.WorkDate,
        attendance.ShiftName,
        AsUtc(attendance.ScheduledStartUtc),
        AsUtc(attendance.ScheduledEndUtc),
        AsUtc(attendance.CheckedInAtUtc),
        attendance.CheckedOutAtUtc is DateTime checkedOutAt ? AsUtc(checkedOutAt) : null,
        attendance.ActualWorkingMinutes,
        attendance.CheckedOutAtUtc is null ? "CheckedIn" : "CheckedOut");

    private static DateTimeOffset AsUtc(DateTime time) => new(time, TimeSpan.Zero);

    private static bool ViolatesUniqueIndex(DbUpdateException ex, string indexName) =>
        ex.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>().Any(error =>
            error.Number is 2601 or 2627 && error.Message.Contains($"'{indexName}'", StringComparison.Ordinal));

    private static KeyNotFoundException AssignmentNotFound() =>
        new("Không tìm thấy phân công.");

    private static AttendanceConflictException AssignmentAlreadyCheckedIn() =>
        new("Phân công này đã được Check-in.");

    private static AttendanceConflictException OpenAttendanceExists() =>
        new("Bạn đang có một phiên chấm công chưa Check-out.");

    private static AttendanceConflictException OutsideCheckInWindow() =>
        new("Chỉ có thể Check-in trong khung giờ của ca làm việc.");

    private static AttendanceConflictException AlreadyCheckedOut() =>
        new("Phiên chấm công này đã được Check-out.");
}
