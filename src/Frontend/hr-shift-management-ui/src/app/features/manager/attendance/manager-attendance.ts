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
import { firstValueFrom } from 'rxjs';

import { ManagerAttendanceService } from
  '../../../core/services/manager-attendance.service';

import {
  AttendanceEmployeeOption,
  ManagerAttendanceResponse,
  ManagerAttendanceRow,
  ManagerAttendanceStatus
} from '../../../core/models/manager-attendance.model';

import { vietnamDate } from
  '../../../shared/time/vietnam-time';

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
  fromDate = vietnamDate(Date.now() - 6 * 86400000);
  toDate = vietnamDate(Date.now());

  report: ManagerAttendanceResponse | null = null;

  loading = false;
  exporting = false;

  errorMessage = '';
  employeeError = '';
  exportMessage = '';

  page = 1;
  readonly pageSize = 20;

  private readonly timeFormatter = new Intl.DateTimeFormat(
    'vi-VN',
    {
      timeZone: 'Asia/Ho_Chi_Minh',
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23'
    }
  );

  ngOnInit(): void {
    this.loadEmployees();
    this.loadReport();
  }

  // Lay danh sach nhan vien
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
          this.employeeError =
            'Không thể tải danh sách nhân viên.';
          this.cdr.markForCheck();
        }
      });
  }

  // Kiem tra bo loc
  private validateDates(): boolean {
    if (
      !this.fromDate ||
      !this.toDate ||
      this.fromDate > this.toDate
    ) {
      this.errorMessage =
        'Vui lòng chọn khoảng thời gian hợp lệ.';
      return false;
    }

    return true;
  }

  // Lay du lieu cham cong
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
      pageSize: this.pageSize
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
    this.loadReport();
  }

  resetFilters(): void {
    this.employeeId = '';
    this.fromDate = vietnamDate(Date.now() - 6 * 86400000);
    this.toDate = vietnamDate(Date.now());
    this.page = 1;
    this.loadReport();
  }

  changePage(nextPage: number): void {
    if (
      this.loading ||
      nextPage < 1 ||
      nextPage > this.totalPages
    ) {
      return;
    }

    this.page = nextPage;
    this.loadReport();
  }

  get totalPages(): number {
    return Math.max(
      1,
      Math.ceil(
        (this.report?.totalCount ?? 0) / this.pageSize
      )
    );
  }

  // Dinh dang ngay
  formatDate(value: string): string {
    const parts = value.split('-');

    if (parts.length !== 3) {
      return value;
    }

    return `${parts[2]}/${parts[1]}/${parts[0]}`;
  }

  // Dinh dang gio Viet Nam
  formatTime(value: string | null): string {
    if (!value) {
      return '—';
    }

    const date = new Date(value);

    if (Number.isNaN(date.getTime())) {
      return '—';
    }

    return this.timeFormatter.format(date);
  }

  // Tinh tong thoi gian lam viec
  durationLabel(row: ManagerAttendanceRow): string {
    if (
      !row.checkedInAtUtc ||
      !row.checkedOutAtUtc
    ) {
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

    if (
      Number.isNaN(start) ||
      Number.isNaN(end) ||
      end < start
    ) {
      return '—';
    }

    const totalMinutes = Math.floor(
      (end - start) / 60000
    );

    const hours = Math.floor(totalMinutes / 60);
    const minutes = totalMinutes % 60;

    return `${hours}h ${String(minutes).padStart(2, '0')}m`;
  }

  // Phat hien Check-in sau gio bat dau ca
  isLate(row: ManagerAttendanceRow): boolean {
    if (!row.checkedInAtUtc) {
      return false;
    }

    return new Date(row.checkedInAtUtc).getTime() >
      new Date(row.scheduledStartUtc).getTime();
  }

  // Hien thi trang thai theo mau giao dien
  statusLabel(row: ManagerAttendanceRow): string {
    switch (row.status) {
      case 'NotStarted':
        return 'Chưa đến giờ';

      case 'NotCheckedIn':
        return 'Chưa check-in';

      case 'MissingCheckIn':
        return 'Thiếu check-in';

      case 'InProgress':
        return 'Đang làm việc';

      case 'MissingCheckOut':
        return 'Thiếu check-out';

      case 'Completed':
        return this.isLate(row) ? 'Đi muộn' : 'Đi đúng';

      default:
        return 'Không xác định';
    }
  }

  isMissing(status: ManagerAttendanceStatus): boolean {
    return (
      status === 'MissingCheckIn' ||
      status === 'MissingCheckOut'
    );
  }

  // Bao ve cac o CSV khi mo bang Excel
  private csvCell(value: string): string {
    const safe = /^[=+\-@\t\r]/.test(value)
      ? `'${value}`
      : value;

    return `"${safe.replace(/"/g, '""')}"`;
  }

  // Xuat toan bo du lieu dang loc ra file CSV
  async exportReport(): Promise<void> {
    if (this.exporting || this.loading) {
      return;
    }

    if (!this.validateDates()) {
      return;
    }

    const employeeId = this.employeeId;
    const fromDate = this.fromDate;
    const toDate = this.toDate;

    this.exporting = true;
    this.errorMessage = '';
    this.exportMessage = '';
    this.cdr.markForCheck();

    try {
      const allRows: ManagerAttendanceRow[] = [];
      let exportPage = 1;

      // API cho phep toi da 100 ban ghi moi lan
      while (true) {
        const result = await firstValueFrom(
          this.service.getReport({
            employeeId,
            fromDate,
            toDate,
            page: exportPage,
            pageSize: 100
          })
        );

        allRows.push(...result.items);

        if (!result.hasMore || result.items.length === 0) {
          break;
        }

        exportPage++;
      }

      if (allRows.length === 0) {
        this.exportMessage =
          'Không có dữ liệu để xuất báo cáo.';
        return;
      }

      const lines: string[][] = [
        [
          'Nhân viên',
          'Ngày làm',
          'Ca',
          'Check-in',
          'Check-out',
          'Thời gian',
          'Trạng thái'
        ],
        ...allRows.map(row => [
          row.employeeName,
          this.formatDate(row.workDate),
          row.shiftName,
          this.formatTime(row.checkedInAtUtc),
          this.formatTime(row.checkedOutAtUtc),
          this.durationLabel(row),
          this.statusLabel(row)
        ])
      ];

      const csv = lines
        .map(line =>
          line.map(value => this.csvCell(value)).join(',')
        )
        .join('\r\n');

      // BOM giup Excel doc tieng Viet co dau
      const blob = new Blob(
        ['\uFEFF', csv],
        { type: 'text/csv;charset=utf-8;' }
      );

      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');

      link.href = url;
      link.download =
        `Bao_cao_cham_cong_${fromDate}_${toDate}.csv`;

      document.body.appendChild(link);
      link.click();
      link.remove();

      setTimeout(() => URL.revokeObjectURL(url), 1000);

      this.exportMessage =
        `Đã xuất ${allRows.length} bản ghi chấm công.`;

    } catch {
      this.errorMessage =
        'Xuất báo cáo thất bại. Vui lòng thử lại.';

    } finally {
      this.exporting = false;
      this.cdr.markForCheck();
    }
  }
}
