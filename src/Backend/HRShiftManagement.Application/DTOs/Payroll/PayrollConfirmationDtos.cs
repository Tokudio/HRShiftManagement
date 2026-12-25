using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HRShiftManagement.Application.DTOs.Payroll;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmPayrollRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    [Required, RegularExpression("^[0-9A-Fa-f]{64}$")] string PreviewHash);

public sealed record PayrollSummary(
    Guid PayrollId, int Year, int Month, DateOnly FromDate, DateOnly ToDate,
    DateOnly PeriodStart, DateOnly PeriodEndExclusive,
    int TotalEmployees, long TotalWorkingMinutes, decimal TotalAmount, string Currency,
    DateTimeOffset ConfirmedAtUtc, Guid ConfirmedByUserId, string PreviewHash, int CalculationVersion)
{
    public string Status => "Confirmed";
    public decimal TotalWorkingHours => TotalWorkingMinutes / 60m;
}

public sealed record PayrollHistoryPage(IReadOnlyList<PayrollSummary> Items, int Page, int PageSize, bool HasMore);

public sealed record PayrollDetail(PayrollSummary Payroll, IReadOnlyList<PayrollItemSnapshot> Items);

public sealed record PayrollItemSnapshot(
    Guid UserId, string EmployeeCodeSnapshot, string FullNameSnapshot, PayrollRate? Rate,
    long TotalWorkingMinutes, decimal TotalSalary, int AttendanceCount, PayrollEvidence Evidence)
{
    public decimal TotalWorkingHours => TotalWorkingMinutes / 60m;
    public decimal TotalRoundedHours => Evidence.AttendanceDetails.Sum(d => d.RoundedHours);
}

public sealed record PayrollEvidence(
    int Version, IReadOnlyList<AttendancePayrollDetail> AttendanceDetails, IReadOnlyList<PayrollLeave> ApprovedLeaves,
    IReadOnlyList<PayrollWarning> Warnings);

public sealed class PayrollRuleException(string code, string message, int statusCode = 409) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}
