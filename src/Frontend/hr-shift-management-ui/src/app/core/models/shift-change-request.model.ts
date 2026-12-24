export interface CreateShiftChangeRequest {
  shiftAssignmentId: string;
  reason: string;
}

export interface ShiftChangeRequest {
  id: string;
  originalShiftAssignmentId: string;
  shiftAssignmentId: string | null;
  workDate: string;
  shiftName: string;
  scheduledStartUtc: string;
  scheduledEndUtc: string;
  reason: string;
  status: string;
  createdAt: string;
  updatedAt: string | null;
  rejectionReason?: string | null;
  reviewedAtUtc?: string | null;
  reviewedByUserId?: string | null;
}

export interface ShiftChangeRequestPage {
  items: ShiftChangeRequest[];
  page: number;
  hasMore: boolean;
}
