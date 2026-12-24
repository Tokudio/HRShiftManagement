namespace HRShiftManagement.Application.DTOs.Reports;

// US 6.1 - Xem bao cao nhan su

// ==========================================
// 1. THONG KE TONG QUAN NHAN SU
// ==========================================

public sealed record HrEmployeeSummary(
    int TotalEmployees,
    int ActiveEmployees,
    int InactiveEmployees,
    int LockedEmployees,
    int NewEmployees,
    int WorkingEmployees,
    int RestingEmployees,
    int OnLeaveToday
);

// ==========================================
// 2. THONG KE CHAM CONG
// ==========================================

public sealed record HrAttendanceSummary(
    int AssignedShifts,
    int CheckedInShifts,
    int CompletedShifts,
    int LateCheckIns,
    int MissingCheckIns,
    int MissingCheckOuts,
    long TotalWorkingMinutes
)
{
    // Tong so gio lam viec
    public double TotalWorkingHours =>
        Math.Round(TotalWorkingMinutes / 60.0, 2);
}

// ==========================================
// 3. THONG KE NGHI PHEP
// ==========================================

public sealed record HrLeaveSummary(
    int PendingRequests,
    int ApprovedRequests,
    int RejectedRequests
)
{
    // Tong so don nghi phep
    public int TotalRequests =>
        PendingRequests
        + ApprovedRequests
        + RejectedRequests;
}

// ==========================================
// 4. THONG KE NHAN SU THEO PHONG BAN
// ==========================================

public sealed record HrDepartmentSummary(
    string Department,
    int TotalEmployees,
    int ActiveEmployees,
    int InactiveEmployees,
    int LockedEmployees,
    int NewEmployees
);

// ==========================================
// 5. KET QUA BAO CAO NHAN SU
// ==========================================

public sealed record HrReportResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    HrEmployeeSummary Employees,
    HrAttendanceSummary Attendance,
    HrLeaveSummary Leave,
    IReadOnlyList<HrDepartmentSummary> Departments,
    IReadOnlyList<string> DepartmentOptions
);