import { HttpErrorResponse } from '@angular/common/http';
import { Money, Period, PayrollWarning } from './payroll.models';

const zone = 'Asia/Ho_Chi_Minh';
const integer = new Intl.NumberFormat('vi-VN');
const dateTime = new Intl.DateTimeFormat('vi-VN', {
  timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit',
  hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
});

export const months = Array.from({ length: 12 }, (_, index) => index + 1);
export const periodLabel = (p: Period) => `${String(p.month).padStart(2, '0')}/${p.year}`;
export const periodKey = (p: Period) => p.year * 12 + p.month;
export const samePeriod = (a: Period, b: Period) => a.year === b.year && a.month === b.month;
export const validPeriod = (p: Period) =>
  Number.isInteger(p.year) && p.year >= 2000 && p.year <= 2100 && months.includes(p.month);

export function currentPeriod(now = new Date()): Period {
  const parts = new Intl.DateTimeFormat('en', { timeZone: zone, year: 'numeric', month: 'numeric' }).formatToParts(now);
  return { year: Number(parts.find(p => p.type === 'year')?.value), month: Number(parts.find(p => p.type === 'month')?.value) };
}
export function lastPeriod(now = new Date()): Period {
  const { year, month } = currentPeriod(now);
  return month === 1 ? { year: year - 1, month: 12 } : { year, month: month - 1 };
}

export function money(value: Money | null | undefined): string {
  if (value == null) return 'Chưa tính được';
  if (typeof value === 'number' && (!Number.isFinite(value) || Math.abs(value) > Number.MAX_SAFE_INTEGER))
    return 'Vượt độ chính xác hiển thị';
  const [whole, fraction] = String(value).split('.');
  if (!/^\d+$/.test(whole) || (fraction && !/^\d+$/.test(fraction))) return 'Không đọc được số tiền';
  const decimals = fraction?.replace(/0+$/, '');
  return `${integer.format(BigInt(whole))}${decimals ? ',' + decimals : ''} ₫`;
}
export function duration(minutes: number): string {
  if (!Number.isSafeInteger(minutes) || minutes < 0) return 'Vượt độ chính xác hiển thị';
  return `${integer.format(Math.floor(minutes / 60))} giờ ${minutes % 60} phút`;
}
export const workDate = (date: string | null) => date ? date.split('-').reverse().join('/') : '—';
export const localTime = (date: string | null) => {
  const parsed = date ? new Date(date) : null;
  return parsed && !Number.isNaN(parsed.getTime()) ? dateTime.format(parsed) : '—';
};
export const validHash = (hash: unknown): hash is string => typeof hash === 'string' && /^[a-f\d]{64}$/i.test(hash);
export const validHourlyRate = (value: string) =>
  /^\d+(?:[.,]\d{1,2})?$/.test(value.trim()) && Number(value.replace(',', '.')) >= 0.01 &&
  Number(value.replace(',', '.')) <= 100_000_000;

const labels: Record<string, string> = {
  MissingCheckIn: 'Thiếu Check-in', MissingCheckOut: 'Thiếu Check-out',
  MissingWorkingMinutes: 'Thiếu số phút làm việc', MissingSalaryRate: 'Chưa có đơn giá hiệu lực',
  MissingEmployeeProfile: 'Thiếu hồ sơ nhân viên', MissingEmployeeCode: 'Thiếu mã nhân viên',
  MissingEmployeeName: 'Thiếu họ tên', OverlappingAttendance: 'Chấm công chồng lấn',
  PartialLeaveRequiresReview: 'Cần rà soát phép một phần',
  AttendanceDuringApprovedLeave: 'Chấm công giao với phép đã duyệt',
  InvalidAttendanceDuration: 'Thời lượng chấm công không hợp lệ',
  AttendanceAssignmentMismatch: 'Chấm công không khớp phân công',
  UnfinishedShiftInPeriod: 'Ca thuộc kỳ chưa kết thúc', PayrollPeriodNotClosed: 'Kỳ lương chưa kết thúc',
  LockedEmployee: 'Tài khoản đã khóa', PayrollEmptyPeriod: 'Kỳ chưa có nhân viên',
  PayrollAlreadyConfirmed: 'Kỳ đã có bảng lương chính thức', PayrollAmountOverflow: 'Tổng tiền vượt giới hạn lưu',
};
export const warningLabel = (code: string) => Object.hasOwn(labels, code) ? labels[code] : code;
export const warningSeverity = (warning: PayrollWarning) =>
  warning.severity === 1 ? 'Cần xử lý trước khi xác nhận' : warning.code === 'LockedEmployee' ? 'Thông tin' : 'Cần kiểm tra';

export const errorCode = (error: unknown): string | undefined =>
  error instanceof HttpErrorResponse && typeof error.error?.code === 'string' ? error.error.code : undefined;
export function readError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 401) return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
    if (error.status === 403) return 'Bạn không có quyền xem dữ liệu tiền lương.';
    if (error.status === 404) return 'Không tìm thấy dữ liệu được yêu cầu.';
    if (error.status === 0) return 'Không kết nối được với máy chủ.';
  }
  return 'Không tải được dữ liệu tiền lương. Hãy thử tải lại.';
}
