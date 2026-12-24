export type ManagerShiftChangeStatus = 'Pending' | 'Approved' | 'Rejected';

export interface ManagerShiftChangeRequestItem {
  id: string;
  employeeId: string;
  employeeName: string;
  originalShiftAssignmentId: string;
  shiftAssignmentId: string | null;
  workDate: string;
  shiftName: string;
  scheduledStartUtc: string;
  scheduledEndUtc: string;
  reason: string;
  status: ManagerShiftChangeStatus;
  rejectionReason: string | null;
  reviewedAtUtc: string | null;
  reviewedByUserId: string | null;
  createdAtUtc: string;
}

export interface ManagerShiftChangeRequestPage {
  items: ManagerShiftChangeRequestItem[];
  totalCount: number;
  page: number;
  pageSize: number;
  hasNextPage: boolean;
}

export interface ApproveShiftChangePayload {
  newShiftId?: string | null;
  newWorkDate?: string | null;
}

export interface ShiftChangeDecisionResponse {
  id: string;
  status: ManagerShiftChangeStatus;
  rejectionReason: string | null;
  reviewedAtUtc: string | null;
  reviewedByUserId: string | null;
  newShiftAssignmentId: string | null;
  newShiftName: string | null;
  newWorkDate: string | null;
}

