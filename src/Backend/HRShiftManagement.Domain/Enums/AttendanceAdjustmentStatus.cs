namespace HRShiftManagement.Domain.Enums;

/// <summary>
/// Trạng thái điều chỉnh chấm công do Quản lý thiết lập.
/// </summary>
public enum AttendanceAdjustmentStatus
{
    None = 0,
    ManualAdjusted = 1,
    ExcusedAbsence = 2,
    UnexcusedAbsence = 3,
    Cancelled = 4
}

