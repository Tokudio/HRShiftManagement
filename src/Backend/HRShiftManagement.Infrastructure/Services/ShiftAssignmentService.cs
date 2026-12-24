
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Data;

using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftAssignments;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;

using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public class ShiftAssignmentService : IShiftAssignmentService
{
    private readonly ApplicationDbContext _db;
    private readonly NotificationPublisher _notifications;
    private readonly ILeaveRequestLock? _requestLock;


    public ShiftAssignmentService(
        ApplicationDbContext db, NotificationPublisher notifications, ILeaveRequestLock? requestLock = null)
    {
        _db = db;
        _notifications = notifications;
        _requestLock = requestLock;
    }


    // =====================================================
    // US 2.2 - 1. Lay danh sach nhan vien dang hoat dong
    // =====================================================
    public async Task<List<EmployeeOptionResponse>>
        GetEmployeesAsync(CancellationToken ct = default)
    {
        return await _db.Users
            .AsNoTracking()
            .Where(u => u.Role == UserRole.Employee
                     && u.Status == UserStatus.Active)
            .OrderBy(u => u.FullName)
            .Select(u => new EmployeeOptionResponse
            {
                Id = u.Id,
                FullName = u.FullName,
                Email = u.Email
            })
            .ToListAsync(ct);
    }

    public async Task<List<ScheduleCellResponse>>
        GetScheduleAsync(
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
    {
        if (from == default ||
            to == default ||
            to < from ||
            to.DayNumber - from.DayNumber > 62)
        {
            throw new ArgumentException(
                "Khoang ngay khong hop le (toi da 63 ngay).");
        }

        var shifts = await _db.Shifts
            .AsNoTracking()
            .OrderBy(s => s.StartTime)
            .ToListAsync(ct);

        var assignments = await _db.ShiftAssignments
            .AsNoTracking()
            .Include(a => a.Employee)
            .Where(a =>
                a.WorkDate >= from &&
                a.WorkDate <= to)
            .ToListAsync(ct);

        var result = new List<ScheduleCellResponse>();

        for (
            var day = from;
            day <= to;
            day = day.AddDays(1))
        {
            foreach (var shift in shifts)
            {
                var assigned = assignments
                    .Where(a =>
                        a.WorkDate == day &&
                        a.ShiftId == shift.Id)
                    .ToList();

                result.Add(new ScheduleCellResponse
                {
                    WorkDate = day,
                    ShiftId = shift.Id,
                    ShiftName = shift.Name,
                    StartTime = shift.StartTime,
                    EndTime = shift.EndTime,
                    MinEmployees = shift.MinEmployees,
                    MaxEmployees = shift.MaxEmployees,
                    AssignedCount = assigned.Count,

                    Employees = assigned
                        .Select(a => new EmployeeOptionResponse
                        {
                            Id = a.Employee.Id,
                            FullName = a.Employee.FullName,
                            Email = a.Employee.Email
                        })
                        .ToList()
                });
            }
        }

        return result;
    }

    // =====================================================
    // US 2.3 - 3. Lay lich lam viec cua mot nhan vien
    // Danh cho Employee
    // =====================================================
    public async Task<List<EmployeeScheduleResponse>>
        GetEmployeeScheduleAsync(
            Guid employeeId,
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
    {
        // Kiem tra ma nhan vien
        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException(
                "Nhan vien khong hop le.");
        }

        // Kiem tra khoang ngay, toi da 7 ngay
        if (from == default ||
            to == default ||
            to < from ||
            to.DayNumber - from.DayNumber > 6)
        {
            throw new ArgumentException(
                "Khoang ngay khong hop le, toi da 7 ngay.");
        }

        // Lay lich lam viec cua nhan vien
        // Du lieu lay tu ShiftAssignments va Shifts
        return await _db.ShiftAssignments
            .AsNoTracking()
            .Where(a =>
                a.EmployeeId == employeeId &&
                a.WorkDate >= from &&
                a.WorkDate <= to)
            .OrderBy(a => a.WorkDate)
            .ThenBy(a => a.Shift.StartTime)
            .Select(a => new EmployeeScheduleResponse
            {
                ShiftAssignmentId = a.Id,
                WorkDate = a.WorkDate,
                ShiftName = a.Shift.Name,
                StartTime = a.Shift.StartTime,
                EndTime = a.Shift.EndTime
            })
            .ToListAsync(ct);
    }

    // =====================================================
    // US 2.2 - 4. Phan mot hoac nhieu nhan vien vao ca
    // =====================================================
    public async Task AssignAsync(
        AssignEmployeesRequest request,
        CancellationToken ct = default)
    {
        // Kiem tra du lieu dau vao
        if (request.ShiftId == Guid.Empty ||
            request.WorkDate == default ||
            request.EmployeeIds == null ||
            request.EmployeeIds.Count == 0)
        {
            throw new ArgumentException(
                "Vui long chon ngay, ca va nhan vien.");
        }

        var ids = request.EmployeeIds
            .Distinct()
            .ToList();

        if (ids.Count != request.EmployeeIds.Count ||
            ids.Any(id => id == Guid.Empty))
        {
            throw new ArgumentException(
                "Danh sach nhan vien khong hop le.");
        }

        // Bat dau Transaction
        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        // Dong bo viec phan ca voi viec duyet nghi phep.
        // Lay khoa theo thu tu co dinh de giam deadlock.
        if (_db.Database.IsSqlServer())
        {
            if (_requestLock is null)
            {
                throw new InvalidOperationException(
                    "Chua cau hinh khoa dong bo nghi phep.");
            }

            foreach (var employeeId in ids.OrderBy(id => id))
            {
                await _requestLock.AcquireAsync(
                    employeeId,
                    ct);
            }
        }

        // Tim ca lam viec
        var shift = await _db.Shifts
            .FirstOrDefaultAsync(
                s => s.Id == request.ShiftId, ct);

        if (shift == null)
        {
            throw new KeyNotFoundException(
                "Khong tim thay ca lam viec.");
        }

        // Kiem tra nhan vien hop le
        var validCount = await _db.Users.CountAsync(
            u => ids.Contains(u.Id)
              && u.Role == UserRole.Employee
              && u.Status == UserStatus.Active,
            ct);

        if (validCount != ids.Count)
        {
            throw new ArgumentException(
                "Co nhan vien khong ton tai, khong hoat dong " +
                "hoac khong thuoc vai tro Employee.");
        }


        // ==========================================
        // KHONG PHAN CA TRUNG NGHI PHEP DA DUYET
        // ==========================================

        // Tao khoang thoi gian thuc te cua ca.
        // Ho tro gio Viet Nam va ca qua dem.
        var targetAssignment = new ShiftAssignment
        {
            ShiftId = shift.Id,
            Shift = shift,
            WorkDate = request.WorkDate
        };

        var (shiftStartUtc, shiftEndUtc) =
            ShiftScheduleTime.GetScheduledWindow(
                targetAssignment);

        // Tim nhan vien co don Approved trung gio.
        var employeesOnLeave = await _db.LeaveRequests
            .AsNoTracking()
            .Where(r =>
                ids.Contains(r.UserId) &&
                r.Status == LeaveRequestStatus.Approved &&
                r.StartTimeUtc < shiftEndUtc &&
                r.EndTimeUtc > shiftStartUtc)
            .Select(r => r.UserId)
            .Distinct()
            .ToListAsync(ct);

        // Neu co bat ky nhan vien nao dang nghi,
        // huy toan bo yeu cau phan ca.
        if (employeesOnLeave.Count > 0)
        {
            var employeeNames = await _db.Users
                .AsNoTracking()
                .Where(u => employeesOnLeave.Contains(u.Id))
                .Select(u => u.FullName)
                .ToListAsync(ct);

            throw new ShiftConflictException(
                "Không thể phân ca cho nhân viên: " +
                string.Join(", ", employeeNames) +
                ". Nhân viên đã được duyệt nghỉ phép " +
                "trong khoảng thời gian của ca làm việc.");
        }


        // Kiem tra so luong nhan vien toi da
        var currentCount = await _db.ShiftAssignments
            .CountAsync(a =>
                a.ShiftId == request.ShiftId &&
                a.WorkDate == request.WorkDate,
                ct);

        if (currentCount + ids.Count > shift.MaxEmployees)
        {
            throw new ShiftConflictException(
                $"Ca chi cho phep toi da {shift.MaxEmployees} " +
                $"nhan vien. Hien da co {currentCount} nguoi.");
        }

        // Kiem tra lich trung trong ngay va ngay lien ke
        // Ho tro ca lam viec qua dem
        var from = request.WorkDate.AddDays(-1);
        var to = request.WorkDate.AddDays(1);

        var existing = await _db.ShiftAssignments
            .Include(a => a.Shift)
            .Where(a =>
                ids.Contains(a.EmployeeId) &&
                a.WorkDate >= from &&
                a.WorkDate <= to)
            .ToListAsync(ct);

        foreach (var employeeId in ids)
        {
            foreach (
                var assignment in existing
                    .Where(a => a.EmployeeId == employeeId))
            {
                // Nhan vien da duoc phan vao ca nay
                if (assignment.ShiftId == shift.Id &&
                    assignment.WorkDate == request.WorkDate)
                {
                    throw new ShiftConflictException(
                        "Nhan vien da duoc phan vao ca nay.");
                }

                // Kiem tra trung thoi gian lam viec
                if (IsOverlapping(
                    shift,
                    request.WorkDate,
                    assignment.Shift,
                    assignment.WorkDate))
                {
                    throw new ShiftConflictException(
                        "Nhan vien da co ca lam viec trung gio.");
                }
            }
        }

        // Lưu phân công và thông báo trong cùng transaction.
        var now = _notifications.UtcNow;
        foreach (var employeeId in ids)
        {
            _db.ShiftAssignments.Add(new ShiftAssignment
            {
                Id = Guid.NewGuid(),
                ShiftId = shift.Id,
                EmployeeId = employeeId,
                WorkDate = request.WorkDate,
                CreatedAt = now.UtcDateTime
            });

            if (_notifications.Enabled)
                _notifications.Add(employeeId, request.WorkDate, shift, NotificationType.ShiftAssigned, "Bạn được phân công ca mới", now);
        }

        await _db.SaveChangesAsync(ct);

        // Xác nhận transaction để phân công và thông báo cùng có hiệu lực.
        await transaction.CommitAsync(ct);
    }

    // =====================================================
    // US 2.2 - 5. Kiem tra hai ca co trung thoi gian
    // =====================================================
    private static bool IsOverlapping(
        Shift first,
        DateOnly firstDate,
        Shift second,
        DateOnly secondDate)
    {
        var start1 = firstDate.ToDateTime(first.StartTime);
        var end1 = firstDate.ToDateTime(first.EndTime);

        var start2 = secondDate.ToDateTime(second.StartTime);
        var end2 = secondDate.ToDateTime(second.EndTime);

        // Xu ly ca qua dem
        if (end1 <= start1)
        {
            end1 = end1.AddDays(1);
        }

        if (end2 <= start2)
        {
            end2 = end2.AddDays(1);
        }

        // Hai khoang thoi gian giao nhau
        return start1 < end2 && start2 < end1;
    }

    // =====================================================
    // US 2.2 - 6. Gỡ một nhân viên khỏi ca làm việc
    // =====================================================
    public async Task<bool> RemoveAsync(
        Guid shiftId,
        DateOnly workDate,
        Guid employeeId,
        CancellationToken ct = default)
    {
        await using var transaction = _notifications.Enabled
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        var assignments = _db.ShiftAssignments.AsQueryable();
        if (_notifications.Enabled)
            assignments = assignments.Include(assignment => assignment.Shift);

        var assignment = await assignments.FirstOrDefaultAsync(a =>
                a.ShiftId == shiftId &&
                a.WorkDate == workDate &&
                a.EmployeeId == employeeId,
                ct);

        if (assignment == null)
        {
            return false;
        }

        _db.ShiftAssignments.Remove(assignment);
        if (_notifications.Enabled)
        {
            var now = _notifications.UtcNow;
            var shift = assignment.Shift;
            if (NotificationPublisher.HasNotEnded(workDate, shift.StartTime, shift.EndTime, _notifications.GetLocalTime(now)))
                _notifications.Add(employeeId, workDate, shift, NotificationType.ShiftUpdated, "Ca làm việc của bạn đã bị gỡ", now);
        }

        await _db.SaveChangesAsync(ct);
        if (transaction != null)
            await transaction.CommitAsync(ct);

        return true;
    }
}
