using System.ComponentModel.DataAnnotations;

namespace HRShiftManagement.Application.DTOs.Reports;

// US 6.1 - Xem bao cao nhan su
public sealed class HrReportQuery : IValidatableObject
{
    // Ngay bat dau
    [Required(ErrorMessage = "Vui lòng chọn ngày bắt đầu.")]
    public DateOnly? FromDate { get; init; }

    // Ngay ket thuc
    [Required(ErrorMessage = "Vui lòng chọn ngày kết thúc.")]
    public DateOnly? ToDate { get; init; }

    // Loc theo phong ban
    public string? Department { get; init; }
    // Kiem tra khoang thoi gian hop le
    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (!FromDate.HasValue || !ToDate.HasValue)
        {
            yield break;
        }

        if (FromDate.Value > ToDate.Value)
        {
            yield return new ValidationResult(
                "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.",
                new[] { nameof(FromDate), nameof(ToDate) });
        }
    }
}