using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Infrastructure.Services;

internal sealed record PayrollShift(
    Guid Id, Guid UserId, Guid ShiftId, string Name, DateOnly WorkDate, DateTime Start, DateTime End);

internal sealed record PayrollAttendance(
    Guid Id, Guid UserId, Guid AssignmentId, Guid? ShiftId, string ShiftName, DateOnly WorkDate,
    DateTime Start, DateTime End, DateTime? CheckedIn, DateTime? CheckedOut, int? Minutes,
    AttendanceAdjustmentStatus AdjustmentStatus = AttendanceAdjustmentStatus.None,
    bool IsPaidLeave = false,
    string? AdjustmentReason = null,
    bool AssignmentMismatch = false);

internal static class PayrollCalculator
{
    internal const int Version = 3;
    internal const int LateGraceMinutes = 30;

    private static readonly JsonSerializerOptions HashOptions = new()
    {
        Converters = { new CanonicalDecimalConverter() }
    };

    /// <summary>
    /// Làm tròn thời gian làm việc hợp lệ (tính theo giờ) xuống bậc 0.5 giờ: floor(hours * 2) / 2.
    /// </summary>
    internal static decimal RoundToHalfHour(decimal validHours) =>
        validHours <= 0m ? 0m : Math.Floor(validHours * 2m) / 2m;

    /// <summary>
    /// Tính số phút đi muộn và số phút làm việc hợp lệ cho ca chấm công:
    /// - Đi muộn <= 30 phút: không khấu trừ thời gian đi muộn.
    /// - Đi muộn > 30 phút: khấu trừ thời gian đi muộn thực tế (tính từ giờ check-in thực tế đến check-out trong khung ca).
    /// </summary>
    internal static (int LateMinutes, int ValidMinutes, decimal RoundedHours) ComputeWorkingTime(
        DateTime scheduledStartUtc,
        DateTime scheduledEndUtc,
        DateTime checkedInUtc,
        DateTime checkedOutUtc)
    {
        var lateMinutes = checkedInUtc > scheduledStartUtc
            ? (int)((checkedInUtc - scheduledStartUtc).Ticks / TimeSpan.TicksPerMinute)
            : 0;

        var effectiveStart = lateMinutes <= LateGraceMinutes ? scheduledStartUtc : checkedInUtc;
        var effectiveEnd = checkedOutUtc < scheduledEndUtc ? checkedOutUtc : scheduledEndUtc;

        var validMinutes = effectiveEnd > effectiveStart
            ? (int)((effectiveEnd - effectiveStart).Ticks / TimeSpan.TicksPerMinute)
            : 0;

        var roundedHours = RoundToHalfHour(validMinutes / 60m);
        return (lateMinutes, validMinutes, roundedHours);
    }

    internal static EmployeePayrollPreview Calculate(
        Guid employeeId, string name, string? employeeCode, bool hasProfile, UserStatus status,
        IEnumerable<PayrollShift> shifts,
        IEnumerable<PayrollAttendance> attendances, IEnumerable<PayrollAttendance> adjacent,
        IEnumerable<PayrollLeave> leaves,
        Func<DateOnly, PayrollRate?> resolveRateForDate,
        PayrollRate? defaultEffectiveRate,
        DateTimeOffset now,
        DateTime from, DateTime to)
    {
        var records = attendances.ToList();
        var scheduled = shifts.ToList();
        var approved = leaves.Where(l => l.StartUtc < l.EndUtc &&
                (Overlaps(from, to, l) ||
                 scheduled.Any(s => Overlaps(s.Start, s.End, l)) ||
                 records.Any(a => Overlaps(a.Start, a.End, l) ||
                                  (a.CheckedIn.HasValue && Overlaps(a.CheckedIn.Value, a.CheckedOut ?? a.CheckedIn.Value, l)))))
            .OrderBy(l => l.StartUtc).ThenBy(l => l.EndUtc).ThenBy(l => l.Id).ToArray();
        var byAssignment = records.ToLookup(a => a.AssignmentId);
        var comparisons = records.Concat(adjacent).ToList();
        var details = new List<AttendancePayrollDetail>();
        PayrollRate? lastAppliedRate = null;

        // 1. Ca được phân công nhưng chưa có bản ghi chấm công / điều chỉnh
        foreach (var shift in scheduled.Where(s => !byAssignment.Contains(s.Id)))
        {
            var coverage = Coverage(shift.Start, shift.End, approved);
            var warnings = new List<PayrollWarning>();
            string attendanceStatus;

            if (coverage == PayrollLeaveCoverage.Full)
            {
                // Nghỉ phép đã duyệt phủ toàn ca (mặc định không hưởng lương = 0đ trừ khi Quản lý cấu hình Vắng có phép hưởng lương)
                attendanceStatus = "ExcusedAbsence";
            }
            else
            {
                attendanceStatus = "MissingCheckInOut";
                if (now < Utc(shift.End))
                {
                    warnings.Add(Warning("UnfinishedShiftInPeriod", "Ca thuộc kỳ lương chưa kết thúc.", employeeId, shift.WorkDate, shift.Id));
                }
                else
                {
                    warnings.Add(Warning("MissingCheckInOut", "Ca thiếu dữ liệu check-in/out. Vui lòng xử lý chấm công trước khi chốt bảng lương.", employeeId, shift.WorkDate, shift.Id));
                }

                if (coverage == PayrollLeaveCoverage.Partial)
                {
                    warnings.Add(Warning("PartialLeaveRequiresReview", "Cần đối chiếu phần ca chưa được nghỉ phép.", employeeId, shift.WorkDate, shift.Id));
                }
            }

            details.Add(new(shift.WorkDate, shift.Id, shift.ShiftId, shift.Name, null,
                Utc(shift.Start), Utc(shift.End), null, null, null, 0, null, 0m, coverage, warnings,
                attendanceStatus, 0, 0m, false, null));
        }

        // 2. Các ca có bản ghi chấm công hoặc đã được Quản lý điều chỉnh
        foreach (var item in records)
        {
            var warnings = new List<PayrollWarning>();
            void Warn(string code, string message, Guid[]? related = null) =>
                warnings.Add(Warning(code, message, employeeId, item.WorkDate, item.Id, related));

            var coverage = Coverage(item.Start, item.End, approved);
            var rateForShift = resolveRateForDate(item.WorkDate);

            // Trường hợp Quản lý đánh dấu Vắng không phép hoặc Hủy ca -> 0 giờ, 0đ, không chặn chốt lương
            if (item.AdjustmentStatus is AttendanceAdjustmentStatus.UnexcusedAbsence or AttendanceAdjustmentStatus.Cancelled)
            {
                var statusCode = item.AdjustmentStatus == AttendanceAdjustmentStatus.UnexcusedAbsence
                    ? "UnexcusedAbsence"
                    : "Cancelled";

                details.Add(new(item.WorkDate, item.AssignmentId, item.ShiftId, item.ShiftName, item.Id,
                    Utc(item.Start), Utc(item.End), null, null, null, 0, null, 0m, coverage, warnings,
                    statusCode, 0, 0m, false, item.AdjustmentReason));
                continue;
            }

            // Trường hợp Quản lý đánh dấu Vắng có phép -> mặc định 0đ; nếu IsPaidLeave = true thì tính theo thời lượng ca làm tròn 0.5h
            if (item.AdjustmentStatus == AttendanceAdjustmentStatus.ExcusedAbsence)
            {
                int validMinutes = 0;
                decimal roundedHours = 0m;
                decimal? appliedRate = null;
                decimal amount = 0m;

                if (item.IsPaidLeave)
                {
                    validMinutes = item.End > item.Start
                        ? (int)((item.End - item.Start).Ticks / TimeSpan.TicksPerMinute)
                        : 0;
                    roundedHours = RoundToHalfHour(validMinutes / 60m);

                    if (rateForShift is null && validMinutes > 0)
                    {
                        Warn("MissingSalaryRate", "Chưa có đơn giá theo giờ hiệu lực cho ngày công.");
                    }
                    else if (rateForShift is not null)
                    {
                        appliedRate = rateForShift.HourlyRate;
                        lastAppliedRate = rateForShift;
                        amount = decimal.Round(roundedHours * rateForShift.HourlyRate, 0, MidpointRounding.AwayFromZero);
                    }
                }

                details.Add(new(item.WorkDate, item.AssignmentId, item.ShiftId, item.ShiftName, item.Id,
                    Utc(item.Start), Utc(item.End), null, null, null, validMinutes, appliedRate, amount, coverage, warnings,
                    "ExcusedAbsence", 0, roundedHours, item.IsPaidLeave, item.AdjustmentReason));
                continue;
            }

            // Trường hợp chấm công thường (None) hoặc Đã chấm công bù (ManualAdjusted)
            var isManual = item.AdjustmentStatus == AttendanceAdjustmentStatus.ManualAdjusted;
            if (!isManual && now < Utc(item.End))
                Warn("UnfinishedShiftInPeriod", "Ca thuộc kỳ lương chưa kết thúc.");
            if (item.AssignmentMismatch)
                Warn("AttendanceAssignmentMismatch", "Nhân viên hoặc ngày công khác với phân công gốc.");

            var conflicts = comparisons.Where(a => a.Id != item.Id &&
                    (a.AssignmentId == item.AssignmentId ||
                     (item.CheckedIn.HasValue && item.CheckedOut > item.CheckedIn &&
                      a.CheckedIn.HasValue && a.CheckedOut > a.CheckedIn &&
                      item.CheckedIn < a.CheckedOut && a.CheckedIn < item.CheckedOut)))
                .Select(a => a.Id).Distinct().Order().ToArray();

            if (conflicts.Length > 0)
                Warn("OverlappingAttendance", "Các bản ghi chấm công trùng phân công hoặc chồng thời gian.", conflicts);

            var conflictingLeaves = !isManual && item.CheckedIn.HasValue && item.CheckedOut is { } endCheck
                ? approved.Where(l => Overlaps(item.CheckedIn.Value, endCheck, l)).Select(l => l.Id).ToArray()
                : [];
            if (!isManual && coverage == PayrollLeaveCoverage.Partial)
                Warn("PartialLeaveRequiresReview", "Cần đối chiếu thời gian làm việc với phần ca nghỉ phép.");
            if (conflictingLeaves.Length > 0)
                Warn("AttendanceDuringApprovedLeave", "Thời gian chấm công giao với khoảng nghỉ đã duyệt.", conflictingLeaves);

            string attendanceStatus = isManual ? "ManualAdjusted" : "Valid";
            int lateMinutes = 0;
            int validMinutesResult = 0;
            decimal roundedHoursResult = 0m;
            decimal? appliedHourlyRate = null;
            decimal? estimatedAmount = 0m;

            if (item.CheckedIn is not { } checkin || item.CheckedOut is not { } checkout)
            {
                attendanceStatus = "MissingCheckInOut";
                estimatedAmount = null;
                Warn("MissingCheckInOut", "Bản ghi thiếu check-in hoặc check-out. Vui lòng xử lý chấm công trước khi chốt.");
            }
            else if (checkout < checkin)
            {
                attendanceStatus = "MissingCheckInOut";
                estimatedAmount = null;
                Warn("InvalidAttendanceDuration", "Thời lượng chấm công không hợp lệ.");
            }
            else if (item.Minutes is null)
            {
                estimatedAmount = null;
                Warn("MissingWorkingMinutes", "Thiếu số phút làm việc được ghi nhận.");
            }
            else if (item.Minutes < 0 || item.Minutes > (long)((checkout - checkin).Ticks / TimeSpan.TicksPerMinute))
            {
                estimatedAmount = null;
                Warn("InvalidAttendanceDuration", "Thời lượng chấm công không hợp lệ.");
            }
            else if (!item.AssignmentMismatch && conflicts.Length == 0 && conflictingLeaves.Length == 0)
            {
                (lateMinutes, validMinutesResult, roundedHoursResult) =
                    ComputeWorkingTime(item.Start, item.End, checkin, checkout);

                if (rateForShift is null && validMinutesResult > 0)
                {
                    Warn("MissingSalaryRate", "Chưa có đơn giá theo giờ hiệu lực cho ngày công.");
                    estimatedAmount = null;
                }
                else if (rateForShift is not null)
                {
                    appliedHourlyRate = rateForShift.HourlyRate;
                    lastAppliedRate = rateForShift;
                    estimatedAmount = decimal.Round(roundedHoursResult * rateForShift.HourlyRate, 0, MidpointRounding.AwayFromZero);
                }
            }

            details.Add(new(item.WorkDate, item.AssignmentId, item.ShiftId, item.ShiftName, item.Id,
                Utc(item.Start), Utc(item.End),
                item.CheckedIn is { } inUtc ? Utc(inUtc) : null,
                item.CheckedOut is { } outUtc ? Utc(outUtc) : null,
                item.Minutes, validMinutesResult, appliedHourlyRate, estimatedAmount, coverage, warnings,
                attendanceStatus, lateMinutes, roundedHoursResult, false, item.AdjustmentReason));
        }

        var ordered = details
            .OrderBy(d => d.WorkDate)
            .ThenBy(d => d.ScheduledStartUtc)
            .ThenBy(d => d.OriginalShiftAssignmentId)
            .ThenBy(d => d.AttendanceId)
            .ToArray();

        var totalMinutes = ordered.Sum(d => (long)d.ValidWorkingMinutes);
        var totalRoundedHours = ordered.Sum(d => d.RoundedHours);
        var totalSalary = ordered.Sum(d => d.EstimatedAmount ?? 0m);
        var effectiveRate = lastAppliedRate ?? defaultEffectiveRate;

        var allWarnings = ordered.SelectMany(detail => detail.Warnings).ToList();
        if (effectiveRate is null && totalMinutes == 0 && !allWarnings.Any(w => w.Code == "MissingSalaryRate"))
            allWarnings.Add(Warning("MissingSalaryRate", "Nhân viên chưa có đơn giá theo giờ hiệu lực trong kỳ.", employeeId,
                severity: PayrollWarningSeverity.Warning));
        if (!hasProfile)
            allWarnings.Add(Warning("MissingEmployeeProfile", "Nhân viên chưa có hồ sơ.", employeeId));
        if (string.IsNullOrWhiteSpace(employeeCode))
            allWarnings.Add(Warning("MissingEmployeeCode", "Hồ sơ chưa có mã nhân viên.", employeeId));
        if (string.IsNullOrWhiteSpace(name))
            allWarnings.Add(Warning("MissingEmployeeName", "Hồ sơ chưa có họ tên.", employeeId));
        if (status == UserStatus.Locked)
            allWarnings.Add(Warning("LockedEmployee", "Tài khoản đang khóa. Preview vẫn giữ ngày công hợp lệ đã lưu.",
                employeeId, severity: PayrollWarningSeverity.Warning));

        return new(employeeId, name, status, totalMinutes, totalMinutes / 60m, totalRoundedHours, totalSalary,
            effectiveRate, ordered, approved, allWarnings,
            allWarnings.All(w => w.Severity != PayrollWarningSeverity.Blocking), employeeCode);
    }

    internal static string Hash(
        DateOnly fromDate, DateOnly toDate, DateOnly? effectiveToDate,
        IEnumerable<EmployeePayrollPreview> employees,
        IReadOnlyList<string> blockingCodes, IEnumerable<PayrollShift> assignments)
    {
        var snapshot = new
        {
            Version,
            FromDate = fromDate,
            ToDate = toDate,
            EffectiveToDate = effectiveToDate,
            BlockingCodes = blockingCodes,
            Assignments = assignments.OrderBy(a => a.Id),
            Employees = employees.Select(e => new
            {
                e.EmployeeId, e.EmployeeCode, e.EmployeeName, e.EmployeeStatus,
                e.TotalWorkingMinutes, e.TotalRoundedHours, e.EstimatedGrossSalary,
                e.EffectiveRate, e.ApprovedLeaves, e.CanConfirm,
                Details = e.AttendanceDetails.Select(d => new
                {
                    d.WorkDate, d.OriginalShiftAssignmentId, d.ShiftId, d.ShiftName, d.AttendanceId,
                    d.ScheduledStartUtc, d.ScheduledEndUtc, d.CheckedInAtUtc, d.CheckedOutAtUtc,
                    d.RecordedWorkingMinutes, d.ValidWorkingMinutes, d.RoundedHours,
                    d.AppliedHourlyRate, d.EstimatedAmount, d.LeaveCoverage,
                    d.AttendanceStatus, d.LateMinutes, d.IsPaidLeave
                }),
                Warnings = e.Warnings.Select(w => new { w.Code, w.WorkDate, w.RecordId, w.RelatedRecordIds, w.Severity })
            })
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot, HashOptions)));
    }

    internal static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static bool Overlaps(DateTime start, DateTime end, PayrollLeave leave) =>
        start < end && Utc(start) < leave.EndUtc && Utc(end) > leave.StartUtc;

    private static PayrollLeaveCoverage Coverage(DateTime start, DateTime end, IEnumerable<PayrollLeave> leaves)
    {
        var coveredUntil = Utc(start);
        var partial = false;
        foreach (var leave in leaves.Where(l => Overlaps(start, end, l)))
        {
            partial = true;
            if (leave.StartUtc > coveredUntil)
                break;

            if (leave.EndUtc > coveredUntil)
                coveredUntil = leave.EndUtc;
            if (coveredUntil >= Utc(end))
                return PayrollLeaveCoverage.Full;
        }
        return partial ? PayrollLeaveCoverage.Partial : PayrollLeaveCoverage.None;
    }

    private static PayrollWarning Warning(string code, string message, Guid employeeId, DateOnly? date = null,
        Guid? id = null, Guid[]? related = null, PayrollWarningSeverity severity = PayrollWarningSeverity.Blocking) =>
        new(code, message, employeeId, date, id, related ?? [], severity);

    private sealed class CanonicalDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("G29", CultureInfo.InvariantCulture));
    }
}
