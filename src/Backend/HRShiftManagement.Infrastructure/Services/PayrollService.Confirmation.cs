using System.Data;
using System.Text.Json;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Configurations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed partial class PayrollService
{
    public async Task<PayrollSummary> ConfirmAsync(ConfirmPayrollRequest request, Guid managerId, CancellationToken ct)
    {
        var start = ValidatePeriod(request.Year, request.Month);
        if (request.PreviewHash is not { Length: 64 } || !request.PreviewHash.All(Uri.IsHexDigit))
            throw new PayrollRuleException("PayrollInvalidHash", "PreviewHash phải có 64 ký tự hex.", 400);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await PayrollWriteLock.AcquireAsync(db, ct);
            if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == managerId &&
                    u.Role == UserRole.Manager && u.Status == UserStatus.Active, ct))
                throw new PayrollRuleException("PayrollInvalidManager", "Phiên Manager không còn hợp lệ.", 401);
            if (ShiftScheduleTime.GetLocalDate(timeProvider.GetUtcNow()) < start.AddMonths(1))
                throw new PayrollRuleException("PayrollPeriodNotClosed", "Kỳ lương chưa kết thúc.");
            if (await ConfirmedIdAsync(request.Year, request.Month, ct) is not null)
                throw DuplicatePeriod();

            var preview = await CalculateAsync(start, ct);
            if (preview.HasBlockingWarnings)
                throw new PayrollRuleException("PayrollHasBlockingWarnings", "Kỳ lương còn điều kiện cần xử lý. Hãy kiểm tra Preview.");
            if (!string.Equals(preview.PreviewHash, request.PreviewHash, StringComparison.OrdinalIgnoreCase))
                throw new PayrollRuleException("PayrollPreviewChanged", "Dữ liệu đã thay đổi. Hãy tải lại Preview.");

            var payrollId = Guid.NewGuid();
            var items = preview.Employees.Select(row => new PayrollItem
            {
                Id = Guid.NewGuid(),
                PayrollId = payrollId,
                UserId = row.EmployeeId,
                EmployeeCodeSnapshot = row.EmployeeCode!,
                FullNameSnapshot = row.EmployeeName,
                SalaryRateId = row.EffectiveRate?.Id,
                HourlyRateSnapshot = row.EffectiveRate?.HourlyRate,
                EffectiveYearSnapshot = row.EffectiveRate?.EffectiveYear,
                EffectiveMonthSnapshot = row.EffectiveRate?.EffectiveMonth,
                TotalWorkingMinutes = row.TotalWorkingMinutes,
                TotalSalary = row.EstimatedGrossSalary,
                AttendanceCount = row.AttendanceDetails.Count(d => d.AttendanceId.HasValue),
                EvidenceJson = JsonSerializer.Serialize(new PayrollEvidence(1, row.AttendanceDetails, row.ApprovedLeaves, row.Warnings))
            }).ToList();
            var payroll = new Payroll
            {
                Id = payrollId,
                Year = request.Year,
                Month = request.Month,
                PeriodStart = preview.PeriodStart,
                PeriodEndExclusive = preview.PeriodEndExclusive,
                TotalEmployees = items.Count,
                TotalWorkingMinutes = items.Sum(i => i.TotalWorkingMinutes),
                TotalAmount = items.Sum(i => i.TotalSalary),
                PreviewHash = preview.PreviewHash,
                CalculationVersion = preview.CalculationVersion,
                ConfirmedAtUtc = timeProvider.GetUtcNow().ToUniversalTime(),
                ConfirmedByUserId = managerId,
                Items = items
            };
            if (payroll.TotalAmount > Payroll.MaxAmount || payroll.TotalAmount != preview.TotalEstimatedGrossSalary ||
                payroll.TotalWorkingMinutes != preview.TotalValidWorkingMinutes || payroll.TotalEmployees != preview.TotalEmployees)
                throw new PayrollRuleException("PayrollInvalidTotals", "Tổng bảng lương vượt giới hạn hoặc không khớp.");

            db.Payrolls.Add(payroll);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ToSummary(payroll);
        }
        catch (DbUpdateException ex) when (ex.GetBaseException() is SqlException { Number: 2601 or 2627 } sql &&
            sql.Message.Contains("'" + PayrollConfiguration.PeriodIndex + "'", StringComparison.Ordinal))
        {
            throw DuplicatePeriod();
        }
        catch (Exception ex) when (PayrollWriteLock.IsTransient(ex, ct))
        {
            throw PayrollWriteLock.TemporarilyUnavailable();
        }
    }

    public async Task<PayrollHistoryPage> GetHistoryAsync(int page, int pageSize, int? year, int? month, CancellationToken ct)
    {
        var rows = await db.Payrolls.AsNoTracking()
            .Where(p => (year == null || p.Year == year) && (month == null || p.Month == month))
            .OrderByDescending(p => p.Year).ThenByDescending(p => p.Month)
            .Skip((page - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        return new(rows.Take(pageSize).Select(ToSummary).ToArray(), page, pageSize, rows.Count > pageSize);
    }

    public async Task<PayrollDetail?> GetDetailAsync(Guid id, CancellationToken ct)
    {
        var payroll = await db.Payrolls.AsNoTracking().Include(p => p.Items).SingleOrDefaultAsync(p => p.Id == id, ct);
        if (payroll is null)
            return null;

        var items = payroll.Items.OrderBy(i => i.UserId).Select(i => new PayrollItemSnapshot(
            i.UserId, i.EmployeeCodeSnapshot, i.FullNameSnapshot,
            i.SalaryRateId is { } rateId
                ? new PayrollRate(rateId, i.HourlyRateSnapshot!.Value, i.EffectiveYearSnapshot!.Value, i.EffectiveMonthSnapshot!.Value)
                : null,
            i.TotalWorkingMinutes, i.TotalSalary, i.AttendanceCount,
            JsonSerializer.Deserialize<PayrollEvidence>(i.EvidenceJson)!)).ToArray();
        return new(ToSummary(payroll), items);
    }

    private Task<Guid?> ConfirmedIdAsync(int year, int month, CancellationToken ct) =>
        db.Payrolls.AsNoTracking().Where(p => p.Year == year && p.Month == month)
            .Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);

    private static PayrollRuleException DuplicatePeriod() =>
        new("PayrollAlreadyConfirmed", "Kỳ này đã có bảng lương được xác nhận.");

    private static PayrollSummary ToSummary(Payroll p) => new(p.Id, p.Year, p.Month, p.PeriodStart, p.PeriodEndExclusive,
        p.TotalEmployees, p.TotalWorkingMinutes, p.TotalAmount, p.Currency, p.ConfirmedAtUtc,
        p.ConfirmedByUserId, p.PreviewHash, p.CalculationVersion);
}
