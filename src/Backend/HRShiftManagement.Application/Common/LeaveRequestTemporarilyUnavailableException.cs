namespace HRShiftManagement.Application.Common;

public sealed class LeaveRequestTemporarilyUnavailableException(string message) : Exception(message);
