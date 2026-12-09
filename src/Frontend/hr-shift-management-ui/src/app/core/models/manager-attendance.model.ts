/**
 * US 3.3 - Theo doi du lieu cham cong
 * Model su dung cho giao dien Manager.
 */

// Cac trang thai cham cong
export type ManagerAttendanceStatus =
  | 'NotStarted'
  | 'NotCheckedIn'
  | 'MissingCheckIn'
  | 'InProgress'
  | 'MissingCheckOut'
  | 'Completed';

// Thong tin cham cong cua mot nhan vien
export interface ManagerAttendanceRow {
  shiftAssignmentId: string;
  employeeId: string;
  employeeName: string;
  workDate: string;
  shiftName: string;
  scheduledStartUtc: string;
  scheduledEndUtc: string;
  checkedInAtUtc: string | null;
  checkedOutAtUtc: string | null;
  status: ManagerAttendanceStatus;
  isLate?: boolean | null;
}

// Du lieu tra ve tu API, co phan trang
export interface ManagerAttendanceResponse {
  items: ManagerAttendanceRow[];
  totalCount: number;
  page: number;
  pageSize: number;
  hasMore: boolean;
}

// Nhan vien trong dropdown loc du lieu
export interface AttendanceEmployeeOption {
  id: string;
  fullName: string;
}

// Bo loc du lieu cham cong
export interface ManagerAttendanceFilter {
  isLate?: boolean;
  employeeId: string;
  fromDate: string;
  toDate: string;
  page: number;
  pageSize: number;
}
