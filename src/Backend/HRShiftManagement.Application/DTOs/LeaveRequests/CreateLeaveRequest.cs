using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HRShiftManagement.Application.DTOs.LeaveRequests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateLeaveRequest
{
    [Required(ErrorMessage = "Vui lòng nhập thời gian bắt đầu.")]
    public string? StartTime { get; init; }

    [Required(ErrorMessage = "Vui lòng nhập thời gian kết thúc.")]
    public string? EndTime { get; init; }

    [Required(ErrorMessage = "Vui lòng nhập lý do nghỉ.")]
    public string? Reason { get; init; }
}
