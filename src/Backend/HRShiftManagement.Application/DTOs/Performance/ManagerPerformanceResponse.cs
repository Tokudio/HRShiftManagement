namespace HRShiftManagement.Application.DTOs.Performance;

// US 5.3 - Theo doi hieu suat nhan vien

// 1. Cac chi so hieu suat
public sealed record EmployeePerformanceMetrics(
    int AssignedShifts,
    int CompletedShifts,
    int LateCheckIns,
    int MissingCheckIns,
    int MissingCheckOuts,
    long TotalWorkingMinutes,
    int BadgesEarned,
    long AwardedPoints
);

// 2. Thong tin hieu suat cua tung nhan vien
public sealed record EmployeePerformanceRow(
    Guid EmployeeId,
    string? EmployeeCode,
    string EmployeeName,
    EmployeePerformanceMetrics Current,
    EmployeePerformanceMetrics? Previous
)
{
    // Chenh lech thoi gian lam viec
    public long? WorkingMinutesChange =>
        Current.TotalWorkingMinutes
        - Previous?.TotalWorkingMinutes;

    // Chenh lech so ca hoan thanh
    public int? CompletedShiftsChange =>
        Current.CompletedShifts
        - Previous?.CompletedShifts;

    // Chenh lech so lan di tre
    public int? LateCheckInsChange =>
        Current.LateCheckIns
        - Previous?.LateCheckIns;

    // Chenh lech diem thanh tich
    public long? AwardedPointsChange =>
        Current.AwardedPoints
        - Previous?.AwardedPoints;
}

// 3. Ket qua bao cao hieu suat co phan trang
public sealed record ManagerPerformanceResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    DateOnly PreviousFromDate,
    DateOnly PreviousToDate,
    IReadOnlyList<EmployeePerformanceRow> Items,
    int TotalCount,
    int Page,
    int PageSize
)
{
    public bool HasMore =>
        (long)Page * PageSize < TotalCount;
}

// 4. Danh sach nhan vien cho bo loc
public sealed record PerformanceEmployeeOption(
    Guid Id,
    string FullName
);