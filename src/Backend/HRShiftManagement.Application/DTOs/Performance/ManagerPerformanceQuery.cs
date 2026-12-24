using System.ComponentModel.DataAnnotations;

namespace HRShiftManagement.Application.DTOs.Performance;

// US 5.3 - Theo doi hieu suat nhan vien
public sealed class ManagerPerformanceQuery : IValidatableObject
{
    // De trong neu xem tat ca nhan vien
    public Guid? EmployeeId { get; init; }

    // Ngay bat dau
    [Required(ErrorMessage = "Vui lòng chọn ngày bắt đầu.")]
    public DateOnly? FromDate { get; init; }

    // Ngay ket thuc
    [Required(ErrorMessage = "Vui lòng chọn ngày kết thúc.")]
    public DateOnly? ToDate { get; init; }

    // Trang hien tai
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    // So nhan vien tren mot trang
    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    // Kiem tra khoang thoi gian hop le
    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (FromDate.HasValue &&
            ToDate.HasValue &&
            FromDate.Value > ToDate.Value)
        {
            yield return new ValidationResult(
                "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.",
                new[] { nameof(FromDate), nameof(ToDate) });
        }
    }
}