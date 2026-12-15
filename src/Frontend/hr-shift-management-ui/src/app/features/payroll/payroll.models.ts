export type Money = number | string;
export interface Period { year: number; month: number; }
export interface Rate extends PeriodRate { id: string; hourlyRate: Money; }
export interface PeriodRate { effectiveYear: number; effectiveMonth: number; }
export interface SalaryEmployee {
  userId: string; employeeCode: string | null; fullName: string; department: string | null;
  accountStatus: number; currentRateId: string | null; hourlyRate: Money | null;
  effectiveYear: number | null; effectiveMonth: number | null; hasRate: boolean;
}
export interface RateRecord extends Rate {
  userId: string; createdAt: string; updatedAt: string | null; isUsedInConfirmedPayroll: boolean;
}
export interface RatePage {
  items: SalaryEmployee[]; totalCount: number; page: number; pageSize: number; hasNextPage: boolean;
}
export interface RateHistory {
  userId: string; employeeCode: string | null; fullName: string; department: string | null; rates: RateRecord[];
}
export interface CreateRate extends PeriodRate { userId: string; hourlyRate: number; }

export interface PayrollWarning {
  code: string; message: string; employeeId: string; workDate: string | null;
  recordId: string | null; relatedRecordIds: string[]; severity: number;
}
export interface AttendanceEvidence {
  workDate: string; originalShiftAssignmentId: string; shiftId: string | null; shiftName: string;
  attendanceId: string | null; scheduledStartUtc: string; scheduledEndUtc: string;
  checkedInAtUtc: string | null; checkedOutAtUtc: string | null; recordedWorkingMinutes: number | null;
  validWorkingMinutes: number; appliedHourlyRate: Money | null; estimatedAmount: Money | null;
  leaveCoverage: number; warnings: PayrollWarning[];
}
export interface ApprovedLeave { id: string; startUtc: string; endUtc: string; status: number; }
export interface Evidence {
  attendanceDetails: AttendanceEvidence[]; approvedLeaves: ApprovedLeave[]; warnings: PayrollWarning[];
}
export interface PreviewEmployee extends Evidence {
  employeeId: string; employeeCode: string | null; employeeName: string; employeeStatus: number;
  totalWorkingMinutes: number; totalWorkingHours: number; estimatedGrossSalary: Money;
  effectiveRate: Rate | null; canConfirm: boolean;
}
export interface Preview extends Period {
  periodStart: string; periodEndExclusive: string; generatedAtUtc: string; totalEmployees: number;
  totalValidWorkingMinutes: number; totalEstimatedGrossSalary: Money; hasBlockingWarnings: boolean;
  previewHash: string; employees: PreviewEmployee[]; blockingCodes: string[]; canConfirm: boolean;
  confirmedPayrollId: string | null; calculationVersion: number;
}
export interface ConfirmRequest extends Period { previewHash: string; }
export interface PayrollSummary extends Period {
  payrollId: string; periodStart: string; periodEndExclusive: string; totalEmployees: number;
  totalWorkingMinutes: number; totalAmount: Money; currency: string; confirmedAtUtc: string;
  confirmedByUserId: string; previewHash: string; calculationVersion: number;
  status: 'Confirmed'; totalWorkingHours: number;
}
export interface HistoryPage { items: PayrollSummary[]; page: number; pageSize: number; hasMore: boolean; }
export interface PayrollItem {
  userId: string; employeeCodeSnapshot: string; fullNameSnapshot: string; rate: Rate | null;
  totalWorkingMinutes: number; totalSalary: Money; attendanceCount: number; totalWorkingHours: number;
  evidence: Evidence & { version: number };
}
export interface PayrollDetail { payroll: PayrollSummary; items: PayrollItem[]; }
