using System.ComponentModel.DataAnnotations;

namespace HRShiftManagement.Application.DTOs.InternalPosts;

// US 6.4 - Du lieu chinh sua bai dang noi bo
public sealed class UpdateInternalPostRequest
{
    // Tieu de moi cua bai dang
    [Required(ErrorMessage = "Vui lòng nhập tiêu đề.")]
    [StringLength(
        200,
        ErrorMessage = "Tiêu đề không được vượt quá 200 ký tự.")]
    public string Title { get; set; } = string.Empty;

    // Noi dung moi cua bai dang
    [Required(ErrorMessage = "Vui lòng nhập nội dung.")]
    [StringLength(
        10000,
        ErrorMessage = "Nội dung không được vượt quá 10000 ký tự.")]
    public string Content { get; set; } = string.Empty;
}
