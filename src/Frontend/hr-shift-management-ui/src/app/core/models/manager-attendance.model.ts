/**
 * US 3.3 - Theo doi & xu ly du lieu cham cong
 * Model su dung cho giao dien Quan ly.
 */

export type ManagerAttendanceStatus =
  | 'Valid'
  | 'MissingCheckInOut'
  | 'ManualAdjusted'
  | 'ExcusedAbsence'
  | 'UnexcusedAbsence'
  | 'Cancelled'
  | 'NotStarted'
  | 'InProgress'
  | 'NotCheckedIn'
  | 'MissingCheckIn'
  | 'MissingCheckOut'
  | 'Completed';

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
  lateMinutes?: number | null;
  attendanceId?: string | null;
  isPaidLeave?: boolean;
  adjustmentReason?: string | null;
  adjustedByName?: string | null;
  adjustedAtUtc?: string | null;
  isPayrollLocked?: boolean;
}

export interface ManagerAttendanceResponse {
  items: ManagerAttendanceRow[];
  totalCount: number;
  page: number;
  pageSize: number;
  hasMore: boolean;
}

export interface AttendanceEmployeeOption {
  id: string;
  fullName: string;
}

export interface ManagerAttendanceFilter {
  isLate?: boolean;
  status?: string;
  employeeId: string;
  fromDate: string;
  toDate: string;
  page: number;
  pageSize: number;
}

export interface ManualAttendanceAdjustRequest {
  checkInAtUtc: string;
  checkOutAtUtc: string;
  reason: string;
}

export interface ExcusedAbsenceRequest {
  isPaidLeave: boolean;
  reason: string;
}

export interface AttendanceReasonRequest {
  reason: string;
}
