// US 6.1 - Xem bao cao nhan su

// ==========================================
// 1. BO LOC BAO CAO
// ==========================================

export interface HrReportFilter {
  fromDate: string;
  toDate: string;
  department?: string;
}

// ==========================================
// 2. THONG KE TONG QUAN NHAN SU
// ==========================================

export interface HrEmployeeSummary {
  totalEmployees: number;
  activeEmployees: number;
  inactiveEmployees: number;
  lockedEmployees: number;
  newEmployees: number;
  workingEmployees: number;
  restingEmployees: number;
  onLeaveToday: number;
}

// ==========================================
// 3. THONG KE CHAM CONG
// ==========================================

export interface HrAttendanceSummary {
  assignedShifts: number;
  checkedInShifts: number;
  completedShifts: number;
  lateCheckIns: number;
  missingCheckIns: number;
  missingCheckOuts: number;
  totalWorkingMinutes: number;
  totalWorkingHours: number;
}

// ==========================================
// 4. THONG KE NGHI PHEP
// ==========================================

export interface HrLeaveSummary {
  pendingRequests: number;
  approvedRequests: number;
  rejectedRequests: number;
  totalRequests: number;
}

// ==========================================
// 5. THONG KE THEO PHONG BAN
// ==========================================

export interface HrDepartmentSummary {
  department: string;
  totalEmployees: number;
  activeEmployees: number;
  inactiveEmployees: number;
  lockedEmployees: number;
  newEmployees: number;
}

// ==========================================
// 6. KET QUA BAO CAO NHAN SU
// ==========================================

export interface HrReportResponse {
  fromDate: string;
  toDate: string;
  employees: HrEmployeeSummary;
  attendance: HrAttendanceSummary;
  leave: HrLeaveSummary;
  departments: HrDepartmentSummary[];
  departmentOptions: string[];
}