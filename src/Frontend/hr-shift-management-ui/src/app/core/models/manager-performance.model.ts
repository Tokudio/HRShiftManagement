// US 5.3 - Theo doi hieu suat nhan vien

// 1. Danh sach nhan vien cho bo loc
export interface PerformanceEmployeeOption {
  id: string;
  fullName: string;
}

// 2. Bo loc hieu suat nhan vien
export interface ManagerPerformanceFilter {
  employeeId: string;
  fromDate: string;
  toDate: string;
  page: number;
  pageSize: number;
}

// 3. Cac chi so hieu suat trong mot ky
export interface EmployeePerformanceMetrics {
  assignedShifts: number;
  completedShifts: number;
  lateCheckIns: number;
  missingCheckIns: number;
  missingCheckOuts: number;
  totalWorkingMinutes: number;
  badgesEarned: number;
  awardedPoints: number;
}

// 4. Hieu suat cua tung nhan vien
export interface EmployeePerformanceRow {
  employeeId: string;
  employeeCode: string | null;
  employeeName: string;

  // Hieu suat ky hien tai
  current: EmployeePerformanceMetrics;

  // Hieu suat ky truoc
  previous: EmployeePerformanceMetrics | null;

  // Muc thay doi giua hai ky
  workingMinutesChange: number | null;
  completedShiftsChange: number | null;
  lateCheckInsChange: number | null;
  awardedPointsChange: number | null;
}

// 5. Ket qua bao cao tra ve tu Backend
export interface ManagerPerformanceResponse {
  fromDate: string;
  toDate: string;

  previousFromDate: string;
  previousToDate: string;

  items: EmployeePerformanceRow[];

  // Phan trang
  totalCount: number;
  page: number;
  pageSize: number;
  hasMore: boolean;
}