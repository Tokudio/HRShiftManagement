using System.Data;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class SalaryRateService(
    ApplicationDbContext db,
    TimeProvider timeProvider) : ISalaryRateService
{
    public async Task<SalaryRatePageResponse> GetCurrentRatesAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ArgumentException("Thông số phân trang không hợp lệ.");
        }

        var localToday = ShiftScheduleTime.GetLocalDate(timeProvider.GetUtcNow());
        var currentPeriodKey = localToday.Year * 12 + localToday.Month;

        var employeesQuery =
            from u in db.Users.AsNoTracking()
            join p in db.EmployeeProfiles.AsNoTracking()
                on u.Id equals p.UserId into profileGroup
            from profile in profileGroup.DefaultIfEmpty()
            where u.Role == UserRole.Employee
            select new
            {
                u.Id,
                EmployeeCode = profile != null ? profile.EmployeeCode : null,
                FullName = profile != null ? profile.FullName : u.FullName,
                Department = profile != null ? profile.Department : null,
                u.Status
            };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            employeesQuery = employeesQuery.Where(e =>
                e.FullName.ToLower().Contains(term) ||
                (e.EmployeeCode != null && e.EmployeeCode.ToLower().Contains(term)) ||
                (e.Department != null && e.Department.ToLower().Contains(term)));
        }

        var totalCount = await employeesQuery.CountAsync(ct);

        var pagedEmployees = await employeesQuery
            .OrderBy(e => e.FullName)
            .ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var userIds = pagedEmployees.Select(e => e.Id).ToList();

        var effectiveRates = await db.EmployeeSalaryRates
            .AsNoTracking()
            .Where(r => userIds.Contains(r.UserId) &&
                        (r.EffectiveYear * 12 + r.EffectiveMonth) <= currentPeriodKey)
            .OrderByDescending(r => r.EffectiveYear)
            .ThenByDescending(r => r.EffectiveMonth)
            .ToListAsync(ct);

        var latestRateByUser = effectiveRates
            .GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.First());

        var items = pagedEmployees.Select(emp =>
        {
            latestRateByUser.TryGetValue(emp.Id, out var rate);
            return new EmployeeSalaryRateSummaryItem(
                emp.Id,
                emp.EmployeeCode,
                emp.FullName,
                emp.Department,
                emp.Status,
                rate?.Id,
                rate?.HourlyRate,
                rate?.EffectiveYear,
                rate?.EffectiveMonth,
                rate is not null);
        }).ToList();

        return new SalaryRatePageResponse(
            items,
            totalCount,
            page,
            pageSize,
            (long)page * pageSize < totalCount);
    }

    public async Task<EmployeeSalaryRateHistoryResponse> GetHistoryByUserAsync(
        Guid userId,
        CancellationToken ct)
    {
        var employee = await (
            from u in db.Users.AsNoTracking()
            join p in db.EmployeeProfiles.AsNoTracking()
                on u.Id equals p.UserId into profileGroup
            from profile in profileGroup.DefaultIfEmpty()
            where u.Id == userId && u.Role == UserRole.Employee
            select new
            {
                u.Id,
                EmployeeCode = profile != null ? profile.EmployeeCode : null,
                FullName = profile != null ? profile.FullName : u.FullName,
                Department = profile != null ? profile.Department : null
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Không tìm thấy nhân viên.");

        var rates = await db.EmployeeSalaryRates
            .AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.EffectiveYear)
            .ThenByDescending(r => r.EffectiveMonth)
            .Select(r => new EmployeeSalaryRateHistoryItem(
                r.Id,
                r.UserId,
                r.HourlyRate,
                r.EffectiveYear,
                r.EffectiveMonth,
                r.CreatedAt,
                r.UpdatedAt,
                db.PayrollItems.Any(item => item.SalaryRateId == r.Id)))
            .ToListAsync(ct);

        return new EmployeeSalaryRateHistoryResponse(
            employee.Id,
            employee.EmployeeCode,
            employee.FullName,
            employee.Department,
            rates);
    }

    public Task<EmployeeSalaryRateHistoryItem> CreateAsync(
        CreateSalaryRateRequest request,
        Guid managerId,
        CancellationToken ct) => InWriteTransactionAsync(() => CreateCoreAsync(request, managerId, ct), ct);

    private async Task<EmployeeSalaryRateHistoryItem> CreateCoreAsync(
        CreateSalaryRateRequest request,
        Guid managerId,
        CancellationToken ct)
    {
        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == request.UserId, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy tài khoản nhân viên.");

        if (user.Role != UserRole.Employee)
        {
            throw new ArgumentException("Chỉ có thể thiết lập mức lương cho tài khoản nhân viên.");
        }

        bool duplicateExists = await db.EmployeeSalaryRates
            .AnyAsync(r =>
                r.UserId == request.UserId &&
                r.EffectiveYear == request.EffectiveYear &&
                r.EffectiveMonth == request.EffectiveMonth, ct);

        if (duplicateExists)
        {
            throw new InvalidOperationException(
                $"Nhân viên đã có mức lương hiệu lực cho tháng {request.EffectiveMonth:D2}/{request.EffectiveYear}.");
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var entity = new EmployeeSalaryRate(
            request.UserId,
            request.HourlyRate,
            request.EffectiveYear,
            request.EffectiveMonth,
            managerId.ToString(),
            nowUtc);

        var effectivePeriod = request.EffectiveYear * 12 + request.EffectiveMonth;
        if (await db.PayrollItems.AnyAsync(i => i.UserId == request.UserId &&
            (i.Payroll.ToDate.Year * 12 + i.Payroll.ToDate.Month) >= effectivePeriod &&
            (i.EffectiveYearSnapshot == null ||
             i.EffectiveYearSnapshot * 12 + i.EffectiveMonthSnapshot < effectivePeriod), ct))
            throw new PayrollRuleException("SalaryRateAlreadyUsed", "Mức lương hồi tố sẽ thay đổi đơn giá của kỳ đã xác nhận.");


        try
        {
            db.EmployeeSalaryRates.Add(entity);
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.GetBaseException() is SqlException { Number: 2601 or 2627 } sql &&
            sql.Message.Contains("'IX_EmployeeSalaryRates_UserId_EffectiveYear_EffectiveMonth'", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Nhân viên đã có mức lương hiệu lực cho tháng {request.EffectiveMonth:D2}/{request.EffectiveYear}.");
        }

        return new EmployeeSalaryRateHistoryItem(
            entity.Id,
            entity.UserId,
            entity.HourlyRate,
            entity.EffectiveYear,
            entity.EffectiveMonth,
            entity.CreatedAt,
            entity.UpdatedAt,
            false);
    }

    public Task<EmployeeSalaryRateHistoryItem> UpdateAsync(
        Guid id,
        UpdateSalaryRateRequest request,
        Guid managerId,
        CancellationToken ct) => InWriteTransactionAsync(() => UpdateCoreAsync(id, request, managerId, ct), ct);

    private async Task<EmployeeSalaryRateHistoryItem> UpdateCoreAsync(
        Guid id,
        UpdateSalaryRateRequest request,
        Guid managerId,
        CancellationToken ct)
    {
        var entity = await db.EmployeeSalaryRates
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy mức lương.");

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await db.PayrollItems.AnyAsync(i => i.SalaryRateId == id, ct))
            throw new PayrollRuleException("SalaryRateAlreadyUsed", "Mức lương đã được sử dụng trong bảng lương xác nhận.");

        entity.UpdateRate(request.HourlyRate, managerId.ToString(), nowUtc);

        await db.SaveChangesAsync(ct);

        return new EmployeeSalaryRateHistoryItem(
            entity.Id,
            entity.UserId,
            entity.HourlyRate,
            entity.EffectiveYear,
            entity.EffectiveMonth,
            entity.CreatedAt,
            entity.UpdatedAt,
            false);
    }
    private async Task<T> InWriteTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await PayrollWriteLock.AcquireAsync(db, ct);
            var result = await action();
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (PayrollWriteLock.IsTransient(ex, ct))
        {
            throw PayrollWriteLock.TemporarilyUnavailable();
        }
    }
}

