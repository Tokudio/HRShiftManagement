using System.ComponentModel.DataAnnotations;

namespace HRShiftManagement.Application.DTOs.LeaveRequests;

// US 4.2 - Thong tin don nghi phep danh cho Manager
public sealed record ManagerLeaveRequestItem(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    string Reason,
    DateTime StartTimeUtc,
    DateTime EndTimeUtc,
    string Status,
    string? RejectionReason,
    DateTime CreatedAt,
    DateTime? ReviewedAtUtc
);

// Danh sach don nghi phep co phan trang
public sealed record ManagerLeaveRequestPage(
    IReadOnlyList<ManagerLeaveRequestItem> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasMore
);

// Du lieu Manager gui khi tu choi don
public sealed class RejectLeaveRequestRequest
{
    [Required(ErrorMessage = "Vui lòng nhập lý do từ chối.")]
    [MaxLength(1000, ErrorMessage =
        "Lý do từ chối không được vượt quá 1000 ký tự.")]
    public string? Reason { get; init; }
}

// Ket qua sau khi Manager xu ly don
public sealed record LeaveDecisionResponse(
    ManagerLeaveRequestItem Request,
    int RemovedShiftAssignments
);
