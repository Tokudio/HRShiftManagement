namespace HRShiftManagement.Application.Common;

public sealed class LeaveRequestOverlapException()
    : Exception("Khoảng nghỉ trùng với yêu cầu đang chờ duyệt hoặc đã duyệt của bạn.");
