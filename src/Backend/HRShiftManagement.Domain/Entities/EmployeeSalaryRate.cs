using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

/// <summary>
/// Mức lương theo giờ (VND) của nhân viên có hiệu lực từ một tháng/năm cụ thể.
/// </summary>
public sealed class EmployeeSalaryRate : BaseEntity
{
    private EmployeeSalaryRate() { }

    public EmployeeSalaryRate(
        Guid userId,
        decimal hourlyRate,
        int effectiveYear,
        int effectiveMonth,
        string createdBy,
        DateTime createdAtUtc)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Mã tài khoản nhân viên không hợp lệ.", nameof(userId));
        }

        ValidateHourlyRate(hourlyRate);
        ValidateEffectivePeriod(effectiveYear, effectiveMonth);

        Id = Guid.NewGuid();
        UserId = userId;
        HourlyRate = hourlyRate;
        EffectiveYear = effectiveYear;
        EffectiveMonth = effectiveMonth;
        CreatedAt = createdAtUtc;
        CreatedBy = createdBy;
    }

    public Guid UserId { get; private set; }
    public User User { get; private set; } = null!;

    public decimal HourlyRate { get; private set; }
    public int EffectiveYear { get; private set; }
    public int EffectiveMonth { get; private set; }

    public void UpdateRate(decimal hourlyRate, string updatedBy, DateTime updatedAtUtc)
    {
        ValidateHourlyRate(hourlyRate);

        HourlyRate = hourlyRate;
        UpdatedAt = updatedAtUtc;
        UpdatedBy = updatedBy;
    }

    private static void ValidateHourlyRate(decimal hourlyRate)
    {
        if (hourlyRate < 0.01m)
        {
            throw new ArgumentException("Mức lương theo giờ tối thiểu là 0,01 VND.", nameof(hourlyRate));
        }

        if (hourlyRate > 100_000_000m)
        {
            throw new ArgumentException("Mức lương theo giờ vượt quá giới hạn cho phép.", nameof(hourlyRate));
        }

        if (hourlyRate != decimal.Round(hourlyRate, 2))
        {
            throw new ArgumentException("Mức lương theo giờ có tối đa hai chữ số thập phân.", nameof(hourlyRate));
        }
    }

    private static void ValidateEffectivePeriod(int year, int month)
    {
        if (year is < 2000 or > 2100)
        {
            throw new ArgumentException("Năm hiệu lực không hợp lệ (2000 - 2100).", nameof(year));
        }

        if (month is < 1 or > 12)
        {
            throw new ArgumentException("Tháng hiệu lực phải từ 1 đến 12.", nameof(month));
        }
    }
}

