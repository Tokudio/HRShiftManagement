using HRShiftManagement.Domain.Enums;

namespace HRShiftManagement.Application.DTOs.Payroll;

public sealed record PayrollPreviewResponse(
    int Year, int Month, DateOnly PeriodStart, DateOnly PeriodEndExclusive,
    DateTimeOffset GeneratedAtUtc, int TotalEmployees, long TotalValidWorkingMinutes,
    decimal TotalEstimatedGrossSalary, bool HasBlockingWarnings, string PreviewHash,
    IReadOnlyList<EmployeePayrollPreview> Employees,
    IReadOnlyList<string> BlockingCodes, bool CanConfirm, Guid? ConfirmedPayrollId,
    int CalculationVersion);

public sealed record EmployeePayrollPreview(
    Guid EmployeeId, string EmployeeName, UserStatus EmployeeStatus, long TotalWorkingMinutes,
    decimal TotalWorkingHours, decimal EstimatedGrossSalary, PayrollRate? EffectiveRate,
    IReadOnlyList<AttendancePayrollDetail> AttendanceDetails, IReadOnlyList<PayrollLeave> ApprovedLeaves,
    IReadOnlyList<PayrollWarning> Warnings, bool CanConfirm, string? EmployeeCode);

public sealed record PayrollRate(Guid Id, decimal HourlyRate, int EffectiveYear, int EffectiveMonth);

public sealed record PayrollLeave(
    Guid Id, DateTimeOffset StartUtc, DateTimeOffset EndUtc, LeaveRequestStatus Status);

public enum PayrollLeaveCoverage { None, Partial, Full }
public enum PayrollWarningSeverity { Warning, Blocking }

public sealed record PayrollWarning(
    string Code, string Message, Guid EmployeeId, DateOnly? WorkDate, Guid? RecordId,
    IReadOnlyList<Guid> RelatedRecordIds, PayrollWarningSeverity Severity);

public sealed record AttendancePayrollDetail(
    DateOnly WorkDate, Guid OriginalShiftAssignmentId, Guid? ShiftId, string ShiftName,
    Guid? AttendanceId, DateTimeOffset ScheduledStartUtc, DateTimeOffset ScheduledEndUtc,
    DateTimeOffset? CheckedInAtUtc, DateTimeOffset? CheckedOutAtUtc, int? RecordedWorkingMinutes,
    int ValidWorkingMinutes, decimal? AppliedHourlyRate, decimal? EstimatedAmount,
    PayrollLeaveCoverage LeaveCoverage, IReadOnlyList<PayrollWarning> Warnings);
