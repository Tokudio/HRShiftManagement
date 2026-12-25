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
        ValidateDateRange(request.FromDate, request.ToDate);
        if (request.PreviewHash is not { Length: 64 } || !request.PreviewHash.All(Uri.IsHexDigit))
            throw new PayrollRuleException("PayrollInvalidHash", "PreviewHash phải có 64 ký tự hex.", 400);

        var todayVn = ShiftScheduleTime.GetLocalDate(timeProvider.GetUtcNow());
        if (request.FromDate > todayVn)
            throw new PayrollRuleException("PayrollFuturePeriod", "Không thể xác nhận kỳ lương ở tương lai.", 400);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await PayrollWriteLock.AcquireAsync(db, ct);
            if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == managerId &&
                    u.Role == UserRole.Manager && u.Status == UserStatus.Active, ct))
                throw new PayrollRuleException("PayrollInvalidManager", "Phiên Quản lý không còn hợp lệ.", 401);

            var preview = await CalculateAsync(request.FromDate, request.ToDate, ct);
            if (preview.HasBlockingWarnings)
                throw new PayrollRuleException("PayrollHasBlockingWarnings", "Kỳ lương còn điều kiện cần xử lý. Hãy kiểm tra bảng lương tạm tính.");
            if (!string.Equals(preview.PreviewHash, request.PreviewHash, StringComparison.OrdinalIgnoreCase))
                throw new PayrollRuleException("PayrollPreviewChanged", "Dữ liệu đã thay đổi. Hãy tải lại bảng lương tạm tính.");

            var payrollId = Guid.NewGuid();
            var items = new List<PayrollItem>(preview.Employees.Count);
            var shiftEntries = new List<PayrollShiftEntry>();

            foreach (var row in preview.Employees)
            {
                var itemId = Guid.NewGuid();
                items.Add(new PayrollItem
                {
                    Id = itemId,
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
                    EvidenceJson = JsonSerializer.Serialize(new PayrollEvidence(2, row.AttendanceDetails, row.ApprovedLeaves, row.Warnings))
                });

                foreach (var detail in row.AttendanceDetails)
                {
                    shiftEntries.Add(new PayrollShiftEntry
                    {
                        Id = Guid.NewGuid(),
                        PayrollId = payrollId,
                        PayrollItemId = itemId,
                        UserId = row.EmployeeId,
                        OriginalShiftAssignmentId = detail.OriginalShiftAssignmentId,
                        AttendanceId = detail.AttendanceId,
                        WorkDate = detail.WorkDate,
                        ValidWorkingMinutes = detail.ValidWorkingMinutes,
                        RoundedHours = detail.RoundedHours,
                        HourlyRate = detail.AppliedHourlyRate ?? 0m,
                        Amount = detail.EstimatedAmount ?? 0m,
                        AttendanceStatus = detail.AttendanceStatus
                    });
                }
            }

            // Kiểm tra lại trong transaction có sp_getapplock để tuyệt đối không tính trùng ca
            var entryIds = shiftEntries.Select(e => e.OriginalShiftAssignmentId).ToList();
            if (entryIds.Count > 0 && await db.PayrollShiftEntries.AsNoTracking()
                    .AnyAsync(e => entryIds.Contains(e.OriginalShiftAssignmentId), ct))
            {
                throw DuplicateShiftPayment();
            }

            var effectiveToDate = preview.EffectiveToDate ?? request.ToDate;
            var payroll = new Payroll
            {
                Id = payrollId,
                Year = request.FromDate.Year,
                Month = request.FromDate.Month,
                FromDate = request.FromDate,
                ToDate = effectiveToDate,
                PeriodStart = request.FromDate,
                PeriodEndExclusive = effectiveToDate.AddDays(1),
                TotalEmployees = items.Count,
                TotalWorkingMinutes = items.Sum(i => i.TotalWorkingMinutes),
                TotalAmount = items.Sum(i => i.TotalSalary),
                PreviewHash = preview.PreviewHash,
                CalculationVersion = preview.CalculationVersion,
                ConfirmedAtUtc = timeProvider.GetUtcNow().ToUniversalTime(),
                ConfirmedByUserId = managerId,
                Items = items,
                ShiftEntries = shiftEntries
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
            sql.Message.Contains("'" + PayrollShiftEntryConfiguration.AssignmentUniqueIndex + "'", StringComparison.Ordinal))
        {
            throw DuplicateShiftPayment();
        }
        catch (Exception ex) when (PayrollWriteLock.IsTransient(ex, ct))
        {
            throw PayrollWriteLock.TemporarilyUnavailable();
        }
    }

    public async Task<PayrollHistoryPage> GetHistoryAsync(
        int page, int pageSize, DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
            throw new PayrollRuleException("PayrollInvalidPeriod", "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.", 400);

        var query = db.Payrolls.AsNoTracking().AsQueryable();
        if (fromDate.HasValue)
            query = query.Where(p => p.ToDate >= fromDate.Value);
        if (toDate.HasValue)
            query = query.Where(p => p.FromDate <= toDate.Value);

        var isSqlite = db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;
        List<Payroll> rows;
        if (isSqlite)
        {
            var all = await query.ToListAsync(ct);
            rows = all
                .OrderByDescending(p => p.ConfirmedAtUtc)
                .ThenByDescending(p => p.FromDate)
                .Skip((page - 1) * pageSize)
                .Take(pageSize + 1)
                .ToList();
        }
        else
        {
            rows = await query
                .OrderByDescending(p => p.ConfirmedAtUtc)
                .ThenByDescending(p => p.FromDate)
                .Skip((page - 1) * pageSize)
                .Take(pageSize + 1)
                .ToListAsync(ct);
        }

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

    private static PayrollRuleException DuplicateShiftPayment() =>
        new("PayrollShiftAlreadyPaid", "Một hoặc nhiều ca làm việc trong kỳ đã được thanh toán ở bảng lương khác. Hãy tải lại bảng lương tạm tính.");

    private static PayrollSummary ToSummary(Payroll p) => new(
        p.Id, p.Year, p.Month, p.FromDate, p.ToDate, p.PeriodStart, p.PeriodEndExclusive,
        p.TotalEmployees, p.TotalWorkingMinutes, p.TotalAmount, p.Currency, p.ConfirmedAtUtc,
        p.ConfirmedByUserId, p.PreviewHash, p.CalculationVersion);
}
