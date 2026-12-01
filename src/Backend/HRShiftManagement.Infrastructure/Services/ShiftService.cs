using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.Shifts;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public class ShiftService : IShiftService
{
    private readonly ApplicationDbContext _db;
    private readonly NotificationPublisher _notifications;

    public ShiftService(ApplicationDbContext db, NotificationPublisher notifications)
    {
        _db = db;
        _notifications = notifications;
    }

    // Lay danh sach ca
    public Task<List<ShiftResponse>> ListAsync(
        CancellationToken ct = default)
    {
        return _db.Shifts.AsNoTracking()
            .OrderBy(s => s.StartTime)
            .Select(s => new ShiftResponse
            {
                Id = s.Id,
                Name = s.Name,
                StartTime = s.StartTime,
                EndTime = s.EndTime,
                MinEmployees = s.MinEmployees,
                MaxEmployees = s.MaxEmployees,
                CanDelete = !s.Assignments.Any()
            })
            .ToListAsync(ct);
    }

    // Lay chi tiet mot ca
    public Task<ShiftResponse?> GetAsync(
        Guid id, CancellationToken ct = default)
    {
        return _db.Shifts.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new ShiftResponse
            {
                Id = s.Id,
                Name = s.Name,
                StartTime = s.StartTime,
                EndTime = s.EndTime,
                MinEmployees = s.MinEmployees,
                MaxEmployees = s.MaxEmployees,
                CanDelete = !s.Assignments.Any()
            })
            .FirstOrDefaultAsync(ct);
    }

    // Them ca moi
    public async Task<ShiftResponse> CreateAsync(
        ShiftRequest request,
        CancellationToken ct = default)
    {
        var name = Validate(request);
        await CheckNameAsync(name, null, ct);

        var shift = new Shift
        {
            Id = Guid.NewGuid(),
            Name = name,
            StartTime = request.StartTime!.Value,
            EndTime = request.EndTime!.Value,
            MinEmployees = request.MinEmployees,
            MaxEmployees = request.MaxEmployees,
            CreatedAt = DateTime.UtcNow
        };

        _db.Shifts.Add(shift);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new ShiftConflictException(
                "Khong the tao ca. Ten ca co the da ton tai.");
        }

        return ToResponse(shift, true);
    }

    // Chỉnh sửa mẫu ca
    public async Task<ShiftResponse?> UpdateAsync(
        Guid id, ShiftRequest request,
        CancellationToken ct = default)
    {
        var name = Validate(request);

        await using var transaction = _notifications.Enabled
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        var shift = await _db.Shifts
            .FindAsync(new object[] { id }, ct);

        if (shift == null)
            return null;

        await CheckNameAsync(name, id, ct);

        var previousName = shift.Name;
        var previousStart = shift.StartTime;
        var previousEnd = shift.EndTime;
        var now = _notifications.UtcNow;

        shift.Name = name;
        shift.StartTime = request.StartTime!.Value;
        shift.EndTime = request.EndTime!.Value;
        shift.MinEmployees = request.MinEmployees;
        shift.MaxEmployees = request.MaxEmployees;
        shift.UpdatedAt = now.UtcDateTime;

        try
        {
            await _db.SaveChangesAsync(ct);

            if (transaction != null)
            {
                if (HasScheduleChanged(shift, previousName, previousStart, previousEnd))
                {
                    // So sánh giờ đã lưu vì cột time(0) chỉ giữ độ chính xác đến giây.
                    await _db.Entry(shift).ReloadAsync(ct);
                    if (HasScheduleChanged(shift, previousName, previousStart, previousEnd))
                        await PublishScheduleChangesAsync(shift, previousStart, previousEnd, now, ct);
                }

                await transaction.CommitAsync(ct);
            }
        }
        catch (DbUpdateException)
        {
            throw new ShiftConflictException(
                "Khong the cap nhat ca lam viec.");
        }

        bool canDelete = !await _db.ShiftAssignments
            .AnyAsync(a => a.ShiftId == id, ct);

        return ToResponse(shift, canDelete);
    }

    private static bool HasScheduleChanged(Shift shift, string name, TimeOnly start, TimeOnly end) =>
        shift.Name != name || shift.StartTime != start || shift.EndTime != end;

    private async Task PublishScheduleChangesAsync(
        Shift shift,
        TimeOnly previousStart,
        TimeOnly previousEnd,
        DateTimeOffset utcNow,
        CancellationToken ct)
    {
        var localNow = _notifications.GetLocalTime(utcNow);
        // Ca qua đêm bắt đầu từ hôm qua vẫn có thể đang diễn ra.
        var earliestDate = DateOnly.FromDateTime(localNow.DateTime).AddDays(-1);
        var assignments = await _db.ShiftAssignments
            .Where(assignment => assignment.ShiftId == shift.Id && assignment.WorkDate >= earliestDate)
            .Select(assignment => new { assignment.EmployeeId, assignment.WorkDate })
            .Distinct()
            .ToListAsync(ct);
        var affected = assignments.Where(assignment =>
            NotificationPublisher.HasNotEnded(assignment.WorkDate, previousStart, previousEnd, localNow) ||
            NotificationPublisher.HasNotEnded(assignment.WorkDate, shift.StartTime, shift.EndTime, localNow))
            .ToList();

        if (affected.Count == 0)
            return;

        foreach (var assignment in affected)
        {
            _notifications.Add(assignment.EmployeeId, assignment.WorkDate, shift,
                NotificationType.ShiftUpdated, "Ca làm việc của bạn đã thay đổi", utcNow);
        }

        await _db.SaveChangesAsync(ct);
    }

    // Xoa ca neu khong co lich phan cong
    public async Task<bool> DeleteAsync(
        Guid id, CancellationToken ct = default)
    {
        var shift = await _db.Shifts
            .FindAsync(new object[] { id }, ct);

        if (shift == null)
            return false;

        bool hasAssignments = await _db.ShiftAssignments
            .AnyAsync(a => a.ShiftId == id, ct);

        if (hasAssignments)
        {
            throw new ShiftConflictException(
                "Khong the xoa ca da co lich phan cong.");
        }

        _db.Shifts.Remove(shift);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new ShiftConflictException(
                "Khong the xoa vi ca dang duoc su dung.");
        }

        return true;
    }


    // Kiem tra thong tin ca lam viec
    private static string Validate(ShiftRequest request)
    {
        var name = (request.Name ?? "").Trim();

        if (name.Length < 2 || name.Length > 100)
        {
            throw new ArgumentException(
                "Ten ca phai co tu 2 den 100 ky tu.");
        }

        if (request.StartTime == null ||
            request.EndTime == null)
        {
            throw new ArgumentException(
                "Vui long nhap thoi gian lam viec.");
        }

        var start = request.StartTime.Value.ToTimeSpan();
        var end = request.EndTime.Value.ToTimeSpan();

        // Khong cho phep gio bat dau trung gio ket thuc
        if (start == end)
        {
            throw new ArgumentException(
                "Gio bat dau khong duoc trung gio ket thuc.");
        }

        // Xac dinh ca qua dem
        bool isOvernight = end < start;

        if (isOvernight && !request.ConfirmOvernight)
        {
            throw new ArgumentException(
                "Gio ket thuc nho hon gio bat dau. " +
                "Vui long xac nhan ca lam viec qua dem.");
        }

        // Tinh thoi luong ca
        TimeSpan duration = end - start;

        // Neu ca qua dem thi cong them 1 ngay
        if (isOvernight)
        {
            duration += TimeSpan.FromDays(1);
        }

        // Gioi han tu 30 phut den 12 gio
        if (duration < TimeSpan.FromMinutes(30) ||
            duration > TimeSpan.FromHours(12))
        {
            throw new ArgumentException(
                "Thoi luong ca phai tu 30 phut den 12 gio.");
        }

        if (request.MinEmployees < 1 ||
            request.MaxEmployees < request.MinEmployees ||
            request.MaxEmployees > 10000)
        {
            throw new ArgumentException(
                "So luong nhan vien khong hop le.");
        }

        return name;
    }


    // Kiem tra ten ca trung
    private async Task CheckNameAsync(
        string name, Guid? excludeId,
        CancellationToken ct)
    {
        bool exists = await _db.Shifts.AnyAsync(
            s => s.Name.ToUpper() == name.ToUpper()
              && (!excludeId.HasValue ||
                  s.Id != excludeId.Value), ct);

        if (exists)
            throw new ShiftConflictException(
                "Ten ca da ton tai.");
    }

    // Chuyen Entity thanh DTO
    private static ShiftResponse ToResponse(
        Shift shift, bool canDelete)
    {
        return new ShiftResponse
        {
            Id = shift.Id,
            Name = shift.Name,
            StartTime = shift.StartTime,
            EndTime = shift.EndTime,
            MinEmployees = shift.MinEmployees,
            MaxEmployees = shift.MaxEmployees,
            CanDelete = canDelete
        };
    }
}
