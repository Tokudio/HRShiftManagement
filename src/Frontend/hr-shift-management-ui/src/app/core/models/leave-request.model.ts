export interface CreateLeaveRequest {
  startTime: string;
  endTime: string;
  reason: string;
}

export interface LeaveRequest {
  id: string;
  startTimeUtc: string;
  endTimeUtc: string;
  reason: string;
  status: 'Pending' | 'Approved' | 'Rejected';
  createdAt: string;
  updatedAt: string | null;
}

export interface LeaveRequestPage {
  items: LeaveRequest[];
  page: number;
  hasMore: boolean;
}
