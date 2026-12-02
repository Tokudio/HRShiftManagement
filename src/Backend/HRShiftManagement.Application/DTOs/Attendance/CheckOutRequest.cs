using System.Text.Json.Serialization;

namespace HRShiftManagement.Application.DTOs.Attendance;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CheckOutRequest
{
    [JsonRequired]
    public Guid ShiftAssignmentId { get; init; }
}
