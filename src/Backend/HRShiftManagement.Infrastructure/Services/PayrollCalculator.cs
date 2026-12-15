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
    DateTime Start, DateTime End, DateTime CheckedIn, DateTime? CheckedOut, int? Minutes,
    bool AssignmentMismatch = false);

internal static class PayrollCalculator
{
    internal const int Version = 2;
    private static readonly JsonSerializerOptions HashOptions = new()
    {
        Converters = { new CanonicalDecimalConverter() }
    };

    internal static EmployeePayrollPreview Calculate(
        Guid employeeId, string name, string? employeeCode, bool hasProfile, UserStatus status, IEnumerable<PayrollShift> shifts,
        IEnumerable<PayrollAttendance> attendances, IEnumerable<PayrollAttendance> adjacent,
        IEnumerable<PayrollLeave> leaves, PayrollRate? rate, DateTimeOffset now,
        DateTime from, DateTime to)
    {
        var records = attendances.ToList();
        var scheduled = shifts.ToList();
        var approved = leaves.Where(l => l.StartUtc < l.EndUtc &&
                (Overlaps(from, to, l) ||
                 scheduled.Any(s => Overlaps(s.Start, s.End, l)) ||
                 records.Any(a => Overlaps(a.Start, a.End, l) ||
                                  Overlaps(a.CheckedIn, a.CheckedOut ?? a.CheckedIn, l))))
            .OrderBy(l => l.StartUtc).ThenBy(l => l.EndUtc).ThenBy(l => l.Id).ToArray();
        var byAssignment = records.ToLookup(a => a.AssignmentId);
        var comparisons = records.Concat(adjacent).ToList();
        var details = new List<AttendancePayrollDetail>();

        foreach (var shift in scheduled.Where(s => !byAssignment.Contains(s.Id)))
        {
            var coverage = Coverage(shift.Start, shift.End, approved);
            var warnings = new List<PayrollWarning>();
            if (now < Utc(shift.End))
                warnings.Add(Warning("UnfinishedShiftInPeriod", "Ca thuộc kỳ lương chưa kết thúc.", employeeId, shift.WorkDate, shift.Id));
            if (coverage == PayrollLeaveCoverage.Partial)
                warnings.Add(Warning("PartialLeaveRequiresReview", "Cần đối chiếu phần ca chưa được nghỉ phép.", employeeId, shift.WorkDate, shift.Id));
            if (coverage != PayrollLeaveCoverage.Full && now >= Utc(shift.End))
                warnings.Add(Warning("MissingCheckIn", "Ca đã kết thúc và chưa có Check-in.", employeeId, shift.WorkDate, shift.Id));

            details.Add(new(shift.WorkDate, shift.Id, shift.ShiftId, shift.Name, null,
                Utc(shift.Start), Utc(shift.End), null, null, null, 0, null, null, coverage, warnings));
        }

        foreach (var item in records)
        {
            var warnings = new List<PayrollWarning>();
            void Warn(string code, string message, Guid[]? related = null) =>
                warnings.Add(Warning(code, message, employeeId, item.WorkDate, item.Id, related));

            var coverage = Coverage(item.Start, item.End, approved);
            if (now < Utc(item.End))
                Warn("UnfinishedShiftInPeriod", "Ca thuộc kỳ lương chưa kết thúc.");
            if (item.AssignmentMismatch)
                Warn("AttendanceAssignmentMismatch", "Nhân viên hoặc ngày công khác với phân công gốc.");
            var conflicts = comparisons.Where(a => a.Id != item.Id &&
                    (a.AssignmentId == item.AssignmentId ||
                     (item.CheckedOut > item.CheckedIn && a.CheckedOut > a.CheckedIn &&
                      item.CheckedIn < a.CheckedOut && a.CheckedIn < item.CheckedOut)))
                .Select(a => a.Id).Distinct().Order().ToArray();

            if (conflicts.Length > 0)
                Warn("OverlappingAttendance", "Các bản ghi chấm công trùng phân công hoặc chồng thời gian.", conflicts);

            var conflictingLeaves = approved.Where(l => item.CheckedOut is { } end && Overlaps(item.CheckedIn, end, l))
                .Select(l => l.Id).ToArray();
            if (coverage == PayrollLeaveCoverage.Partial)
                Warn("PartialLeaveRequiresReview", "Cần đối chiếu thời gian làm việc với phần ca nghỉ phép.");
            if (conflictingLeaves.Length > 0)
                Warn("AttendanceDuringApprovedLeave", "Thời gian chấm công giao với khoảng nghỉ đã duyệt.", conflictingLeaves);

            int? eligibleMinutes = null;
            if (item.CheckedOut is not { } checkout)
                Warn("MissingCheckOut", "Bản ghi chưa có Check-out.");
            else if (checkout < item.CheckedIn || (item.Minutes is { } minutes &&
                     (minutes < 0 || minutes > (checkout - item.CheckedIn).Ticks / TimeSpan.TicksPerMinute)))
                Warn("InvalidAttendanceDuration", "Thời lượng chấm công không hợp lệ.");
            else if (item.Minutes is null)
                Warn("MissingWorkingMinutes", "Bản ghi đã Check-out nhưng thiếu số phút làm việc.");
            else if (!item.AssignmentMismatch && conflicts.Length == 0 && conflictingLeaves.Length == 0)
                eligibleMinutes = item.Minutes.Value;

            if (rate is null && eligibleMinutes > 0)
                Warn("MissingSalaryRate", "Chưa có đơn giá theo giờ hiệu lực cho ngày công.");

            details.Add(new(item.WorkDate, item.AssignmentId, item.ShiftId, item.ShiftName, item.Id,
                Utc(item.Start), Utc(item.End), Utc(item.CheckedIn), item.CheckedOut is { } outUtc ? Utc(outUtc) : null,
                item.Minutes, eligibleMinutes ?? 0, eligibleMinutes.HasValue ? rate?.HourlyRate : null, null, coverage, warnings));
        }

        // Làm tròn trên tổng theo nhân viên. Chênh lệch lũy kế giúp chi tiết cộng đúng bằng tổng.
        var ordered = details.OrderBy(d => d.WorkDate).ThenBy(d => d.ScheduledStartUtc)
            .ThenBy(d => d.OriginalShiftAssignmentId).ThenBy(d => d.AttendanceId).ToArray();
        long paidMinutes = 0;
        var total = 0m;
        for (var i = 0; i < ordered.Length; i++)
        {
            var detail = ordered[i];
            if (detail.AppliedHourlyRate is not { } hourlyRate)
                continue;
            paidMinutes += detail.ValidWorkingMinutes;
            var rounded = decimal.Round(paidMinutes * hourlyRate / 60m, 0, MidpointRounding.AwayFromZero);
            ordered[i] = detail with { EstimatedAmount = rounded - total };
            total = rounded;
        }

        var allWarnings = ordered.SelectMany(detail => detail.Warnings).ToList();
        if (rate is null && !allWarnings.Any(w => w.Code == "MissingSalaryRate"))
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

        var totalMinutes = ordered.Sum(d => (long)d.ValidWorkingMinutes);
        return new(employeeId, name, status, totalMinutes, totalMinutes / 60m, total, rate, ordered, approved,
            allWarnings, allWarnings.All(w => w.Severity != PayrollWarningSeverity.Blocking), employeeCode);
    }

    internal static string Hash(int year, int month, IEnumerable<EmployeePayrollPreview> employees,
        IReadOnlyList<string> blockingCodes, IEnumerable<PayrollShift> assignments)
    {
        var snapshot = new
        {
            Version, Year = year, Month = month, BlockingCodes = blockingCodes,
            Assignments = assignments.OrderBy(a => a.Id),
            Employees = employees.Select(e => new
            {
                e.EmployeeId, e.EmployeeCode, e.EmployeeName, e.EmployeeStatus, e.TotalWorkingMinutes, e.EstimatedGrossSalary,
                e.EffectiveRate, e.ApprovedLeaves, e.CanConfirm,
                Details = e.AttendanceDetails.Select(d => new
                {
                    d.WorkDate, d.OriginalShiftAssignmentId, d.ShiftId, d.ShiftName, d.AttendanceId,
                    d.ScheduledStartUtc, d.ScheduledEndUtc, d.CheckedInAtUtc, d.CheckedOutAtUtc,
                    d.RecordedWorkingMinutes, d.ValidWorkingMinutes, d.AppliedHourlyRate, d.EstimatedAmount,
                    d.LeaveCoverage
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
