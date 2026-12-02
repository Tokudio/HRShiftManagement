namespace HRShiftManagement.Application.Common;

public sealed class AttendanceConflictException(string message) : Exception(message);
