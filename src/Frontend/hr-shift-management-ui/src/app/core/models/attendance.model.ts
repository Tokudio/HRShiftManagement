export interface EligibleAttendanceShift {
  shiftAssignmentId: string;
  workDate: string;
  shiftName: string;
  scheduledStartUtc: string;
  scheduledEndUtc: string;
}

export interface AttendanceRecord
  extends EligibleAttendanceShift {
  id: string;
  checkedInAtUtc: string;
  checkedOutAtUtc: string | null;
  actualWorkingMinutes: number | null;
  status: 'CheckedIn' | 'CheckedOut';
  isLate?: boolean;
}

export interface CurrentAttendance {
  openAttendance: AttendanceRecord | null;
  eligibleShifts: EligibleAttendanceShift[];
  lastCheckedOutAttendance: AttendanceRecord | null;
  checkInNotice?: string | null;
  serverTimeUtc?: string | null;
  nextCheckInTransitionUtc?: string | null;
}

export interface AttendanceHistory {
  items: AttendanceRecord[];
  page: number;
  hasMore: boolean;
}
