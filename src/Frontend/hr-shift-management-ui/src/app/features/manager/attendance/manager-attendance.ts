import {
  ChangeDetectorRef,
  Component,
  DestroyRef,
  OnInit,
  inject
} from '@angular/core';

import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, Observable } from 'rxjs';

import { ManagerAttendanceService } from '../../../core/services/manager-attendance.service';
import {
  AttendanceEmployeeOption,
  ManagerAttendanceResponse,
  ManagerAttendanceRow,
  ManagerAttendanceStatus
} from '../../../core/models/manager-attendance.model';
import { vietnamDate } from '../../../shared/time/vietnam-time';
import { formatAttendanceTime } from '../../attendance/attendance-format';

type AdjustmentAction = 'manual' | 'excused' | 'unexcused' | 'cancel';

@Component({
  selector: 'app-manager-attendance',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './manager-attendance.html',
  styleUrl: './manager-attendance.scss'
})
export class ManagerAttendance implements OnInit {
  private readonly service = inject(ManagerAttendanceService);
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);

  employees: AttendanceEmployeeOption[] = [];

  employeeId = '';
  statusFilter = '';
  punctuality: '' | 'true' | 'false' = '';
  fromDate = vietnamDate(Date.now() - 6 * 86400000);
  toDate = vietnamDate(Date.now());

  report: ManagerAttendanceResponse | null = null;

  loading = false;
  exporting = false;

  errorMessage = '';
  employeeError = '';
  exportMessage = '';
  actionMessage = '';

  page = 1;
  readonly pageSize = 20;

  // Modal dieu chinh cham cong
  adjustTarget: ManagerAttendanceRow | null = null;
  adjustAction: AdjustmentAction = 'manual';
  adjustCheckInLocal = '';
  adjustCheckOutLocal = '';
  adjustIsPaidLeave = false;
  adjustReason = '';
  adjustError = '';
  adjustSaving = false;

  private readonly vnDateTimeFormatter = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false
  });

  private get isLateFilter(): boolean | undefined {
    return this.punctuality === '' ? undefined : this.punctuality === 'true';
  }

  ngOnInit(): void {
    this.loadEmployees();
    this.loadReport();
  }

  loadEmployees(): void {
    this.employeeError = '';

    this.service.getEmployees()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: data => {
          this.employees = data;
          this.cdr.markForCheck();
        },
        error: () => {
          this.employeeError = 'Không thể tải danh sách nhân viên.';
          this.cdr.markForCheck();
        }
      });
  }

  private validateDates(): boolean {
    if (!this.fromDate || !this.toDate || this.fromDate > this.toDate) {
      this.errorMessage = 'Vui lòng chọn khoảng thời gian hợp lệ.';
      return false;
    }

    return true;
  }

  loadReport(): void {
    if (!this.validateDates()) {
      return;
    }

    this.loading = true;
    this.errorMessage = '';
    this.exportMessage = '';

    this.service.getReport({
      employeeId: this.employeeId,
      fromDate: this.fromDate,
      toDate: this.toDate,
      page: this.page,
      pageSize: this.pageSize,
      isLate: this.isLateFilter,
      status: this.statusFilter || undefined
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: data => {
          this.report = data;
          this.loading = false;
          this.cdr.markForCheck();
        },
        error: (error: HttpErrorResponse) => {
          this.report = null;
          this.loading = false;
          this.errorMessage =
            typeof error.error?.message === 'string'
              ? error.error.message
              : 'Không thể tải dữ liệu chấm công.';
          this.cdr.markForCheck();
        }
      });
  }

  applyFilters(): void {
    this.page = 1;
    this.actionMessage = '';
    this.loadReport();
  }

  resetFilters(): void {
    this.employeeId = '';
    this.statusFilter = '';
    this.punctuality = '';
    this.fromDate = vietnamDate(Date.now() - 6 * 86400000);
    this.toDate = vietnamDate(Date.now());
    this.page = 1;
    this.actionMessage = '';
    this.loadReport();
  }

  changePage(nextPage: number): void {
    if (this.loading || nextPage < 1 || nextPage > this.totalPages) {
      return;
    }

    this.page = nextPage;
    this.loadReport();
  }

  get totalPages(): number {
    return Math.max(1, Math.ceil((this.report?.totalCount ?? 0) / this.pageSize));
  }

  openAdjustModal(row: ManagerAttendanceRow, initialAction: AdjustmentAction = 'manual'): void {
    if (row.isPayrollLocked) return;
    this.adjustTarget = row;
    this.adjustAction = initialAction;
    this.adjustCheckInLocal = this.utcToVietnamInput(row.checkedInAtUtc ?? row.scheduledStartUtc);
    this.adjustCheckOutLocal = this.utcToVietnamInput(row.checkedOutAtUtc ?? row.scheduledEndUtc);
    this.adjustIsPaidLeave = row.isPaidLeave ?? false;
    this.adjustReason = row.adjustmentReason ?? '';
    this.adjustError = '';
    this.adjustSaving = false;
    this.cdr.markForCheck();
  }

  selectAdjustAction(action: AdjustmentAction): void {
    if (this.adjustSaving) return;
    this.adjustAction = action;
    this.adjustError = '';
  }

  closeAdjustModal(): void {
    if (this.adjustSaving) return;
    this.adjustTarget = null;
    this.adjustError = '';
    this.cdr.markForCheck();
  }

  submitAdjustment(): void {
    const target = this.adjustTarget;
    if (!target || this.adjustSaving) return;

    const reason = this.adjustReason.trim();
    if (!reason) {
      this.adjustError = 'Vui lòng nhập lý do điều chỉnh chấm công.';
      return;
    }

    let request$: Observable<ManagerAttendanceRow>;
    if (this.adjustAction === 'manual') {
      const checkInIso = this.vietnamInputToIso(this.adjustCheckInLocal);
      const checkOutIso = this.vietnamInputToIso(this.adjustCheckOutLocal);
      if (!checkInIso || !checkOutIso) {
        this.adjustError = 'Vui lòng nhập đầy đủ giờ vào và giờ ra hợp lệ.';
        return;
      }
      if (Date.parse(checkOutIso) <= Date.parse(checkInIso)) {
        this.adjustError = 'Giờ ra phải lớn hơn giờ vào.';
        return;
      }
      request$ = this.service.manualAdjust(target.shiftAssignmentId, {
        checkInAtUtc: checkInIso,
        checkOutAtUtc: checkOutIso,
        reason
      });
    } else if (this.adjustAction === 'excused') {
      request$ = this.service.markExcusedAbsence(target.shiftAssignmentId, {
        isPaidLeave: this.adjustIsPaidLeave,
        reason
      });
    } else if (this.adjustAction === 'unexcused') {
      request$ = this.service.markUnexcusedAbsence(target.shiftAssignmentId, { reason });
    } else {
      request$ = this.service.cancelShift(target.shiftAssignmentId, { reason });
    }

    this.adjustSaving = true;
    this.adjustError = '';

    request$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: updated => {
          this.adjustSaving = false;
          this.adjustTarget = null;
          this.actionMessage = `Đã cập nhật trạng thái "${this.statusLabel(updated)}" cho ${updated.employeeName}.`;
          this.loadReport();
        },
        error: (error: HttpErrorResponse) => {
          this.adjustSaving = false;
          this.adjustError =
            typeof error.error?.message === 'string'
              ? error.error.message
              : 'Không thể lưu điều chỉnh chấm công. Vui lòng thử lại.';
          this.cdr.markForCheck();
        }
      });
  }

  formatDate(value: string): string {
    const parts = value.split('-');
    if (parts.length !== 3) return value;
    return `${parts[2]}/${parts[1]}/${parts[0]}`;
  }

  formatDateTime(isoUtc: string | null | undefined): string {
    if (!isoUtc) return '';
    const parsed = new Date(isoUtc);
    return Number.isNaN(parsed.getTime()) ? '' : this.vnDateTimeFormatter.format(parsed);
  }

  readonly formatTime = formatAttendanceTime;

  durationLabel(row: ManagerAttendanceRow): string {
    if (row.status === 'UnexcusedAbsence' || row.status === 'Cancelled') {
      return '0h 00m';
    }
    if (row.status === 'ExcusedAbsence') {
      return row.isPaidLeave ? 'Hưởng lương' : '0h 00m';
    }
    if (!row.checkedInAtUtc || !row.checkedOutAtUtc) {
      if (this.isMissing(row.status)) {
        return 'Thiếu dữ liệu';
      }
      if (row.status === 'InProgress') {
        return 'Đang tính';
      }
      return '—';
    }

    const start = new Date(row.checkedInAtUtc).getTime();
    const end = new Date(row.checkedOutAtUtc).getTime();
    if (Number.isNaN(start) || Number.isNaN(end) || end < start) {
      return '—';
    }

    const totalMinutes = Math.floor((end - start) / 60000);
    const hours = Math.floor(totalMinutes / 60);
    const minutes = totalMinutes % 60;
    return `${hours}h ${String(minutes).padStart(2, '0')}m`;
  }

  punctualityLabel(row: ManagerAttendanceRow): string {
    if (row.isLate == null) return '—';
    if (!row.isLate) return 'Đúng giờ';
    return row.lateMinutes && row.lateMinutes > 0
      ? `Muộn ${row.lateMinutes} phút`
      : 'Đi muộn';
  }

  statusLabel(row: ManagerAttendanceRow): string {
    switch (row.status) {
      case 'Valid':
      case 'Completed':
        return 'Hợp lệ';
      case 'ManualAdjusted':
        return 'Đã chấm công bù';
      case 'ExcusedAbsence':
        return row.isPaidLeave ? 'Vắng có phép (có lương)' : 'Vắng có phép';
      case 'UnexcusedAbsence':
        return 'Vắng không phép';
      case 'Cancelled':
        return 'Hủy ca';
      case 'MissingCheckInOut':
      case 'MissingCheckIn':
      case 'MissingCheckOut':
        return 'Thiếu check-in/out';
      case 'InProgress':
        return 'Đang làm việc';
      case 'NotStarted':
        return 'Chưa đến giờ';
      case 'NotCheckedIn':
        return 'Chưa check-in';
      default:
        return 'Không xác định';
    }
  }

  isMissing(status: ManagerAttendanceStatus): boolean {
    return (
      status === 'MissingCheckInOut' ||
      status === 'MissingCheckIn' ||
      status === 'MissingCheckOut'
    );
  }

  private utcToVietnamInput(isoUtc: string): string {
    const parsed = new Date(isoUtc);
    if (Number.isNaN(parsed.getTime())) return '';
    // Chuyển sang giờ Việt Nam (UTC+7) dạng YYYY-MM-DDTHH:mm cho input datetime-local
    const vnMs = parsed.getTime() + 7 * 60 * 60 * 1000;
    const d = new Date(vnMs);
    const yyyy = d.getUTCFullYear();
    const mm = String(d.getUTCMonth() + 1).padStart(2, '0');
    const dd = String(d.getUTCDate()).padStart(2, '0');
    const hh = String(d.getUTCHours()).padStart(2, '0');
    const mi = String(d.getUTCMinutes()).padStart(2, '0');
    return `${yyyy}-${mm}-${dd}T${hh}:${mi}`;
  }

  private vietnamInputToIso(localValue: string): string | null {
    if (!localValue || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/.test(localValue)) {
      return null;
    }
    const isoWithOffset = localValue.length === 16
      ? `${localValue}:00+07:00`
      : `${localValue}+07:00`;
    const ms = Date.parse(isoWithOffset);
    return Number.isNaN(ms) ? null : new Date(ms).toISOString();
  }

  private csvCell(value: string): string {
    const safe = /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
    return `"${safe.replace(/"/g, '""')}"`;
  }

  async exportReport(): Promise<void> {
    if (this.exporting || this.loading) return;
    if (!this.validateDates()) return;

    const employeeId = this.employeeId;
    const fromDate = this.fromDate;
    const toDate = this.toDate;
    const isLate = this.isLateFilter;
    const status = this.statusFilter || undefined;

    this.exporting = true;
    this.errorMessage = '';
    this.exportMessage = '';
    this.cdr.markForCheck();

    try {
      const allRows: ManagerAttendanceRow[] = [];
      let exportPage = 1;

      while (true) {
        const result = await firstValueFrom(
          this.service.getReport({
            employeeId,
            fromDate,
            toDate,
            page: exportPage,
            pageSize: 100,
            isLate,
            status
          })
        );

        allRows.push(...result.items);
        if (!result.hasMore || result.items.length === 0) break;
        exportPage++;
      }

      if (allRows.length === 0) {
        this.exportMessage = 'Không có dữ liệu để xuất báo cáo.';
        return;
      }

      const lines: string[][] = [
        ['Nhân viên', 'Ngày làm', 'Ca', 'Check-in', 'Check-out', 'Thời gian', 'Trạng thái', 'Giờ vào', 'Ghi chú điều chỉnh'],
        ...allRows.map(row => [
          row.employeeName,
          this.formatDate(row.workDate),
          row.shiftName,
          this.formatTime(row.checkedInAtUtc),
          this.formatTime(row.checkedOutAtUtc),
          this.durationLabel(row),
          this.statusLabel(row),
          this.punctualityLabel(row),
          row.adjustmentReason ?? ''
        ])
      ];

      const csv = lines
        .map(line => line.map(value => this.csvCell(value)).join(','))
        .join('\r\n');

      const blob = new Blob(['\uFEFF', csv], { type: 'text/csv;charset=utf-8;' });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `Bao_cao_cham_cong_${fromDate}_${toDate}.csv`;
      document.body.appendChild(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);

      this.exportMessage = `Đã xuất ${allRows.length} bản ghi chấm công.`;
    } catch {
      this.errorMessage = 'Xuất báo cáo thất bại. Vui lòng thử lại.';
    } finally {
      this.exporting = false;
      this.cdr.markForCheck();
    }
  }
}
