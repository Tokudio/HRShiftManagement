/**
 * US 4.2 - Duyet hoac tu choi don nghi phep
 * Model danh cho giao dien Manager.
 */

// 1. Trang thai don nghi phep
export type ManagerLeaveRequestStatus =
  | 'Pending'
  | 'Approved'
  | 'Rejected';

// 2. Thong tin mot don nghi phep
export interface ManagerLeaveRequestItem {
  id: string;
  employeeId: string;
  employeeName: string;
  reason: string;

  startTimeUtc: string;
  endTimeUtc: string;

  status: ManagerLeaveRequestStatus;

  rejectionReason: string | null;

  createdAt: string;
  reviewedAtUtc: string | null;
}

// 3. Danh sach don nghi phep co phan trang
export interface ManagerLeaveRequestPage {
  items: ManagerLeaveRequestItem[];

  totalCount: number;
  page: number;
  pageSize: number;
  hasMore: boolean;
}

// 4. Du lieu gui khi Manager tu choi don
export interface RejectLeaveRequestRequest {
  reason: string;
}

// 5. Ket qua khi phe duyet hoac tu choi
export interface LeaveDecisionResponse {
  request: ManagerLeaveRequestItem;

  removedShiftAssignments: number;
}
