export interface EmployeeDashboardProfile {
  userId: string;
  fullName: string;
  email: string;
  accountStatus: string;
  hasEmployeeProfile: boolean;
  employeeCode: string | null;
  department: string | null;
  position: string | null;
  phoneNumber: string | null;
}

export interface EmployeeTodayShift {
  shiftAssignmentId: string;
  shiftId: string;
  shiftName: string;
  workDate: string;
  startTime: string;
  endTime: string;
  isOvernight: boolean;
  scheduledStartUtc: string;
  scheduledEndUtc: string;
  attendanceStatusCode: string;
  attendanceStatusLabel: string;
  checkedInAtUtc: string | null;
  checkedOutAtUtc: string | null;
  isPaidLeave: boolean;
  adjustmentReason: string | null;
}

export interface EmployeeUpcomingShift {
  shiftAssignmentId: string;
  shiftId: string;
  workDate: string;
  dayOfWeekLabel: string;
  shiftName: string;
  startTime: string;
  endTime: string;
  isOvernight: boolean;
}

export interface EmployeeMonthlyAttendanceSummary {
  year: number;
  month: number;
  totalAssignedShifts: number;
  completedShifts: number;
  validShifts: number;
  manualAdjustedShifts: number;
  missingCheckInOutShifts: number;
  excusedAbsenceShifts: number;
  unexcusedAbsenceShifts: number;
  cancelledShifts: number;
  upcomingOrInProgressShifts: number;
  totalValidWorkingMinutes: number;
  totalValidWorkingHours: number;
  totalRoundedHours: number;
}

export interface RequestStatusCounts {
  pending: number;
  approved: number;
  rejected: number;
  total: number;
}

export interface EmployeeRecentRequest {
  id: string;
  requestType: 'Leave' | 'ShiftChange' | string;
  requestTypeLabel: string;
  title: string;
  periodText: string;
  reason: string;
  status: 'Pending' | 'Approved' | 'Rejected' | string;
  statusLabel: string;
  rejectionReason: string | null;
  createdAtUtc: string;
  reviewedAtUtc: string | null;
}

export interface EmployeeRequestsSummary {
  leaveRequests: RequestStatusCounts;
  shiftChangeRequests: RequestStatusCounts;
  totalPendingRequests: number;
  totalApprovedRequests: number;
  recentRequests: EmployeeRecentRequest[];
}

export interface EmployeeDashboardNotification {
  id: string;
  title: string;
  message: string;
  type: string;
  isRead: boolean;
  createdAtUtc: string;
}

export interface EmployeeDashboardAchievement {
  totalPoints: number;
  badgeCount: number;
  currentRank: number | null;
  latestBadgeName: string | null;
  latestAwardedAtUtc: string | null;
}

export interface EmployeeDashboardPost {
  id: string;
  title: string;
  excerpt: string;
  authorName: string;
  createdAtUtc: string;
  likesCount: number;
}

export interface EmployeeDashboardRelatedInfo {
  unreadNotificationsCount: number;
  recentNotifications: EmployeeDashboardNotification[];
  achievement: EmployeeDashboardAchievement;
  recentInternalPosts: EmployeeDashboardPost[];
}

export interface EmployeeDashboardResponse {
  today: string;
  generatedAtUtc: string;
  profile: EmployeeDashboardProfile;
  todayShifts: EmployeeTodayShift[];
  upcomingShifts: EmployeeUpcomingShift[];
  attendanceSummary: EmployeeMonthlyAttendanceSummary;
  requestsSummary: EmployeeRequestsSummary;
  relatedInfo: EmployeeDashboardRelatedInfo;
}

