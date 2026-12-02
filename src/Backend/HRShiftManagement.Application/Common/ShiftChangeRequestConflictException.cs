namespace HRShiftManagement.Application.Common;

public sealed class ShiftChangeRequestConflictException(string message) : Exception(message);
