namespace HRShiftManagement.Application.Common;

public sealed class ShiftChangeRequestTemporarilyUnavailableException(Exception innerException)
    : Exception("Chưa thể xử lý yêu cầu đổi ca. Hãy kiểm tra danh sách trước khi gửi lại.", innerException);
