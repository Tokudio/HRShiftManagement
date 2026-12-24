import { CommonModule } from '@angular/common';

import {
  EMPTY,
  expand,
  reduce
} from 'rxjs';

import { ManagerAttendanceService } from
  '../../../core/services/manager-attendance.service';

import { ManagerAttendanceRow } from
  '../../../core/models/manager-attendance.model';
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
import { Subscription } from 'rxjs';

import { ManagerPerformanceService } from
  '../../../core/services/manager-performance.service';

import {
  EmployeePerformanceRow,
  ManagerPerformanceFilter,
  ManagerPerformanceResponse,
  PerformanceEmployeeOption
} from '../../../core/models/manager-performance.model';

import { vietnamDate } from
  '../../../shared/time/vietnam-time';

import {
  formatWorkDate,
  formatWorkingMinutes
} from '../../attendance/attendance-format';

// US 5.3 - Theo doi hieu suat nhan vien

@Component({
  selector: 'app-manager-performance',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './manager-performance.html',
  styleUrl: './manager-performance.scss'
})
export class ManagerPerformance implements OnInit {

  private readonly service =
    inject(ManagerPerformanceService);

  private readonly attendanceService =
  inject(ManagerAttendanceService);

  private chartRequest?: Subscription;

  // ==========================================
  // THONG KE HIEU SUAT
  // ==========================================

  onTimeRate: number | null = null;

  averageHours: number | null = null;

  lateCount = 0;

  completionRate: number | null = null;

  chartLoading = false;

  chartError = '';

  chartData: {
    date: string;
    label: string;
    hours: number;
    height: number;
  }[] = [];

  private readonly cdr =
    inject(ChangeDetectorRef);

  private readonly destroyRef =
    inject(DestroyRef);

  private request?: Subscription;
  private appliedFilter?: ManagerPerformanceFilter;

  // ==========================================
  // 1. KHAI BAO DU LIEU
  // ==========================================

  employees: PerformanceEmployeeOption[] = [];

  report: ManagerPerformanceResponse | null = null;

  selectedRow: EmployeePerformanceRow | null = null;

  // Bo loc
  employeeId = '';
  fromDate = '';
  toDate = '';

  // Trang thai tai du lieu
  loading = false;

  // Thong bao loi
  errorMessage = '';
  employeeError = '';

  // Dinh dang ngay va thoi gian lam viec
  readonly formatDate = formatWorkDate;
  readonly formatMinutes = formatWorkingMinutes;

  // ==========================================
  // 2. KHOI TAO TRANG
  // ==========================================

  ngOnInit(): void {
    this.loadEmployees();
    this.resetFilters();
  }

  // ==========================================
  // 3. LAY DANH SACH NHAN VIEN
  // ==========================================

  private loadEmployees(): void {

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

  // ==========================================
  // 4. DAT LAI BO LOC
  // ==========================================

  resetFilters(): void {

    const now = Date.now();

    this.employeeId = '';

    // Mac dinh 7 ngay gan nhat
    this.fromDate = vietnamDate(
      now - 6 * 86_400_000
    );

    this.toDate = vietnamDate(now);

    this.applyFilters();
  }

  // ==========================================
  // 5. AP DUNG BO LOC
  // ==========================================

    applyFilters(): void {

    this.chartRequest?.unsubscribe();
    this.request?.unsubscribe();

    this.errorMessage = '';
    this.chartError = '';

    this.loading = false;
    this.chartLoading = false;

    this.report = null;
    this.selectedRow = null;

    this.clearStatistics();

    if (
      !this.fromDate ||
      !this.toDate ||
      this.fromDate > this.toDate
    ) {
      this.errorMessage =
        'Vui lòng chọn khoảng thời gian hợp lệ.';

      return;
    }

    const start = Date.parse(this.fromDate);
    const end = Date.parse(this.toDate);

    const numberOfDays =
      (end - start) / 86400000 + 1;

    if (numberOfDays > 366) {

      this.errorMessage =
        'Vui lòng chọn khoảng thời gian tối đa 366 ngày.';

      return;
    }

    this.loadReport({
      employeeId: this.employeeId,
      fromDate: this.fromDate,
      toDate: this.toDate,
      page: 1,
      pageSize: 20
    });

    this.loadPerformanceStatistics();
  }

  // ==========================================
  // 6. LAY BAO CAO HIEU SUAT
  // ==========================================

  private loadReport(
    filter: ManagerPerformanceFilter
  ): void {

    // Huy yeu cau cu khi thay doi bo loc
    this.request?.unsubscribe();

    this.report = null;
    this.selectedRow = null;
    this.loading = false;
    this.errorMessage = '';

    // Kiem tra khoang thoi gian
    if (
      !filter.fromDate ||
      !filter.toDate ||
      filter.fromDate > filter.toDate
    ) {
      this.errorMessage =
        'Vui lòng chọn khoảng ngày hợp lệ.';

      return;
    }

    this.loading = true;

    this.request = this.service.getReport(filter)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({

        next: data => {

          this.appliedFilter = filter;
          this.report = data;

          // Mac dinh chon nhan vien dau tien
          this.selectedRow =
            data.items[0] ?? null;

          this.loading = false;

          this.cdr.markForCheck();
        },

        error: (err: HttpErrorResponse) => {

          this.loading = false;

          this.errorMessage =
            typeof err.error?.message === 'string'
              ? err.error.message
              : 'Không thể tải báo cáo hiệu suất.';

          this.cdr.markForCheck();
        }

      });
  }

  // ==========================================
  // 7. TINH TONG SO TRANG
  // ==========================================

  get totalPages(): number {

    if (!this.report) {
      return 1;
    }

    return Math.max(
      1,
      Math.ceil(
        this.report.totalCount /
        this.report.pageSize
      )
    );
  }

  // ==========================================
  // 8. CHUYEN TRANG
  // ==========================================

  changePage(page: number): void {

    if (
      !this.report ||
      !this.appliedFilter ||
      this.loading ||
      page < 1 ||
      page > this.totalPages ||
      page === this.report.page
    ) {
      return;
    }

    this.loadReport({
      ...this.appliedFilter,
      page
    });
  }

  // ==========================================
  // 9. DINH DANG MUC THAY DOI HIEU SUAT
  // ==========================================

  formatChange(
    value: number | null,
    isMinutes = false
  ): string {

    if (value === null) {
      return 'Chưa có dữ liệu kỳ trước';
    }

    if (value === 0) {
      return 'Không đổi';
    }

    const amount = Math.abs(value);

    const label = isMinutes
      ? this.formatMinutes(amount)
      : String(amount);

    return (value > 0 ? '+' : '-') + label;
  }

  // ==========================================
  // 10. TINH CHIEU RONG BIEU DO SO SANH
  // ==========================================

  barWidth(
    value: number,
    other: number
  ): number {

    const max = Math.max(value, other);

    return max > 0
      ? value * 100 / max
      : 0;
  }
  // ==========================================
// 11. XOA DU LIEU THONG KE CU
// ==========================================

private clearStatistics(): void {

  this.onTimeRate = null;

  this.averageHours = null;

  this.lateCount = 0;

  this.completionRate = null;

  this.chartData = [];
}

// ==========================================
// 12. LAY DU LIEU CHAM CONG
// ==========================================

private loadPerformanceStatistics(): void {

  this.chartRequest?.unsubscribe();

  this.chartLoading = true;
  this.chartError = '';

  const filter = {
    employeeId: this.employeeId,
    fromDate: this.fromDate,
    toDate: this.toDate,
    page: 1,
    pageSize: 100
  };

  this.chartRequest = this.attendanceService
    .getReport(filter)
    .pipe(

      // Lay tat ca cac trang du lieu
      expand(response => {

        if (!response.hasMore) {
          return EMPTY;
        }

        return this.attendanceService.getReport({
          ...filter,
          page: response.page + 1
        });
      }),

      // Gop du lieu cua tat ca cac trang
      reduce((rows, response) => {

        rows.push(...response.items);

        return rows;

      }, [] as ManagerAttendanceRow[]),

      takeUntilDestroyed(this.destroyRef)
    )
    .subscribe({

      next: rows => {

        this.calculateStatistics(rows);

        this.createChart(
          rows,
          filter.fromDate,
          filter.toDate
        );

        this.chartLoading = false;

        this.cdr.markForCheck();
      },

      error: () => {

        this.chartLoading = false;

        this.chartError =
          'Không thể tải dữ liệu thống kê hiệu suất.';

        this.cdr.markForCheck();
      }
    });
}

// ==========================================
// 13. TINH CAC CHI SO HIEU SUAT
// ==========================================

private calculateStatistics(
  rows: ManagerAttendanceRow[]
): void {

  // Cac ca da check-in
  const checkedIn = rows.filter(
    row => !!row.checkedInAtUtc
  );

  // Cac ca da hoan thanh
  const completed = rows.filter(
    row =>
      !!row.checkedInAtUtc &&
      !!row.checkedOutAtUtc
  );

  // Cac ca da hoan thanh hoac da het gio
  const finished = rows.filter(
    row =>
      row.status === 'Completed' ||
      row.status === 'MissingCheckIn' ||
      row.status === 'MissingCheckOut'
  );

  // So lan di muon
  this.lateCount = checkedIn.filter(row => {

    if (row.isLate != null) {
      return row.isLate;
    }

    return Date.parse(row.checkedInAtUtc!) >
      Date.parse(row.scheduledStartUtc);

  }).length;

  // Ty le dung gio
  this.onTimeRate = checkedIn.length > 0
    ? Number((
        (checkedIn.length - this.lateCount)
        / checkedIn.length * 100
      ).toFixed(1))
    : null;

  // Tong thoi gian lam viec
  let totalMinutes = 0;

  const workingDays = new Set<string>();

  for (const row of completed) {

    const minutes = this.getWorkingMinutes(row);

    totalMinutes += minutes;

    // Moi nhan vien moi ngay chi tinh mot lan
    workingDays.add(
      `${row.employeeId}_${row.workDate}`
    );
  }

  // Gio lam trung binh moi nhan vien/ngay
  this.averageHours = workingDays.size > 0
    ? Number((
        totalMinutes / 60 / workingDays.size
      ).toFixed(1))
    : null;

  // Ty le hoan thanh ca
  this.completionRate = finished.length > 0
    ? Number((
        completed.length / finished.length * 100
      ).toFixed(1))
    : null;
}

// ==========================================
// 14. TINH SO PHUT LAM VIEC
// ==========================================

private getWorkingMinutes(
  row: ManagerAttendanceRow
): number {

  if (
    !row.checkedInAtUtc ||
    !row.checkedOutAtUtc
  ) {
    return 0;
  }

  const start = Date.parse(row.checkedInAtUtc);

  const end = Date.parse(row.checkedOutAtUtc);

  if (
    !Number.isFinite(start) ||
    !Number.isFinite(end) ||
    end <= start
  ) {
    return 0;
  }

  return Math.floor(
    (end - start) / 60000
  );
}

// ==========================================
// 15. TAO BIEU DO HIEU SUAT THEO NGAY
// ==========================================

private createChart(
  rows: ManagerAttendanceRow[],
  fromDate: string,
  toDate: string
): void {

  const dailyData = new Map<
    string,
    {
      minutes: number;
      employees: Set<string>;
    }
  >();

  // Tong hop du lieu tung ngay
  for (const row of rows) {

    if (
      !row.checkedInAtUtc ||
      !row.checkedOutAtUtc
    ) {
      continue;
    }

    const date = row.workDate.substring(0, 10);

    if (!dailyData.has(date)) {

      dailyData.set(date, {
        minutes: 0,
        employees: new Set<string>()
      });
    }

    const data = dailyData.get(date)!;

    data.minutes += this.getWorkingMinutes(row);

    data.employees.add(row.employeeId);
  }

  const result: {
    date: string;
    label: string;
    hours: number;
    height: number;
  }[] = [];

  const start = Date.parse(fromDate);

  const end = Date.parse(toDate);

  // Tao day du cac ngay trong khoang thoi gian
  for (
    let time = start;
    time <= end;
    time += 86400000
  ) {

    const date = new Date(time)
      .toISOString()
      .substring(0, 10);

    const data = dailyData.get(date);

    const hours = data && data.employees.size > 0
      ? Number((
          data.minutes / 60 / data.employees.size
        ).toFixed(1))
      : 0;

    const [, month, day] = date.split('-');

    result.push({
      date,
      label: `${day}/${month}`,
      hours,
      height: 0
    });
  }

  // Tinh chieu cao cot bieu do
  const maxHours = Math.max(
    1,
    ...result.map(item => item.hours)
  );

  this.chartData = result.map(item => ({
    ...item,
    height: item.hours / maxHours * 100
  }));
}
}