using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HRShiftManagement.Application.DTOs.ShiftChangeRequests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateShiftChangeRequest
{
    [Required(ErrorMessage = "Vui lòng chọn phân công muốn đổi.")]
    public Guid? ShiftAssignmentId { get; init; }

    [Required(ErrorMessage = "Vui lòng nhập lý do đổi ca.")]
    public string? Reason { get; init; }
}
