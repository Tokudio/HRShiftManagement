import {
  ChangeDetectorRef,
  Component,
  DestroyRef,
  OnInit,
  inject
} from '@angular/core';

import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';

import { HrReportService } from
  '../../../core/services/hr-report.service';

import { ManagerAttendanceService } from
  '../../../core/services/manager-attendance.service';

import { ManagerLeaveRequestService } from
  '../../../core/services/manager-leave-request.service';

import {
  HrReportFilter,
  HrReportResponse
} from '../../../core/models/hr-report.model';

import {
  ManagerAttendanceRow,
  AttendanceEmployeeOption,
  ManagerAttendanceStatus
} from '../../../core/models/manager-attendance.model';

import {
  ManagerLeaveRequestItem,
  ManagerLeaveRequestStatus
} from '../../../core/models/manager-leave-request.model';

import { vietnamDate } from
  '../../../shared/time/vietnam-time';

// US 6.1 - Xem bao cao nhan su
// US 6.3 - Xem bao cao cham cong va nghi phep

type ReportType = 'employees' | 'attendance' | 'leave';

@Component({
  selector: 'app-hr-report',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule
  ],
  templateUrl: './hr-report.html',
  styleUrl: './hr-report.scss'
})
export class HrReport implements OnInit {

  private readonly service =
    inject(HrReportService);

  private readonly attendanceService =
    inject(ManagerAttendanceService);

  private readonly leaveService =
    inject(ManagerLeaveRequestService);

  private readonly cdr =
    inject(ChangeDetectorRef);

  private readonly destroyRef =
    inject(DestroyRef);

  private reportSubscription?: Subscription;

  private detailSubscription?: Subscription;

  private notificationTimer?:
    ReturnType<typeof setTimeout>;

  // ==========================================
  // 1. BO LOC BAO CAO NHAN SU
  // ==========================================

  fromDate = '';

  toDate = '';

  department = '';

  departments: string[] = [];

  // ==========================================
  // 2. DU LIEU BAO CAO NHAN SU
  // ==========================================

  report: HrReportResponse | null = null;

  appliedFilter: HrReportFilter | null = null;

  selectedReport: ReportType | null = null;

  loading = false;

  // ==========================================
  // 3. BO LOC BAO CAO CHI TIET - US 6.3
  // ==========================================

  employees: AttendanceEmployeeOption[] = [];

  employeeId = '';

  detailFromDate = '';

  detailToDate = '';

  employeeError = '';

  detailLoading = false;

  detailError = '';

  // ==========================================
  // 4. DU LIEU CHAM CONG VA NGHI PHEP
  // ==========================================

  attendanceRows: ManagerAttendanceRow[] = [];

  leaveRows: ManagerLeaveRequestItem[] = [];

  // ==========================================
  // 5. PHAN TRANG BAO CAO CHI TIET
  // ==========================================

  detailPage = 1;

  detailPageSize = 10;

  detailTotalCount = 0;

  detailHasMore = false;

  private appliedDetailFilter: {
    employeeId: string;
    fromDate: string;
    toDate: string;
  } | null = null;

  // ==========================================
  // 6. THONG BAO
  // ==========================================

  successMessage = '';

  errorMessage = '';

  // ==========================================
  // 7. DANH SACH NHOM BAO CAO
  // ==========================================

  readonly reportGroups: {
    type: ReportType;
    name: string;
    description: string;
  }[] = [
    {
      type: 'employees',
      name: 'Nhân sự',
      description: 'Số lượng nhân viên theo phòng ban'
    },
    {
      type: 'attendance',
      name: 'Chấm công',
      description: 'Check-in, check-out, trạng thái'
    },
    {
      type: 'leave',
      name: 'Nghỉ phép',
      description: 'Thời gian nghỉ, lý do, trạng thái duyệt'
    }
  ];

  // ==========================================
  // 8. KHOI TAO TRANG
  // ==========================================

  ngOnInit(): void {

    this.destroyRef.onDestroy(() => {
      clearTimeout(this.notificationTimer);
    });

    this.loadEmployees();

    this.resetFilters();
  }

  // ==========================================
  // 9. LAY DANH SACH NHAN VIEN
  // ==========================================

  private loadEmployees(): void {

    this.employeeError = '';

    this.attendanceService.getEmployees()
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
  // 10. THIET LAP BO LOC MAC DINH
  // ==========================================

  resetFilters(): void {

    const today = vietnamDate(Date.now());

    this.fromDate = today.substring(0, 8) + '01';

    this.toDate = today;

    this.department = '';

    this.loadReport(false);
  }

  // ==========================================
  // 11. TAO BAO CAO NHAN SU
  // ==========================================

  generateReport(): void {

    this.loadReport(true);
  }

  private loadReport(showSuccess: boolean): void {

    this.reportSubscription?.unsubscribe();

    this.closeReport();

    this.closeNotification();

    this.loading = false;

    if (!this.fromDate || !this.toDate) {

      this.showError(
        'Vui lòng chọn đầy đủ khoảng thời gian.'
      );

      return;
    }

    if (this.fromDate > this.toDate) {

      this.showError(
        'Ngày bắt đầu không được lớn hơn ngày kết thúc.'
      );

      return;
    }

    const filter: HrReportFilter = {
      fromDate: this.fromDate,
      toDate: this.toDate,
      department: this.department.trim() || undefined
    };

    this.loading = true;

    this.report = null;

    this.appliedFilter = null;

    this.reportSubscription = this.service
      .getReport(filter)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({

        next: result => {

          this.report = result;

          this.appliedFilter = filter;

          this.departments =
            result.departmentOptions ?? [];

          this.loading = false;

          if (showSuccess) {

            this.showSuccess(
              'Tạo báo cáo thành công.'
            );
          }

          this.cdr.markForCheck();
        },

        error: (error: HttpErrorResponse) => {

          this.loading = false;

          this.report = null;

          this.showError(
            this.getErrorMessage(error)
          );

          this.cdr.markForCheck();
        }
      });
  }

  // ==========================================
  // 12. KIEM TRA BO LOC
  // ==========================================

  get filtersChanged(): boolean {

    if (!this.appliedFilter) {
      return true;
    }

    return (
      this.fromDate !== this.appliedFilter.fromDate ||
      this.toDate !== this.appliedFilter.toDate ||
      this.department.trim() !==
        (this.appliedFilter.department ?? '')
    );
  }

  get detailFiltersChanged(): boolean {

    if (!this.appliedDetailFilter) {
      return true;
    }

    return (
      this.employeeId !==
        this.appliedDetailFilter.employeeId ||
      this.detailFromDate !==
        this.appliedDetailFilter.fromDate ||
      this.detailToDate !==
        this.appliedDetailFilter.toDate
    );
  }

  // ==========================================
  // 13. BON THE THONG KE NHAN SU
  // ==========================================

  get totalEmployees(): number {

    return this.report?.employees.totalEmployees ?? 0;
  }

  get workingEmployees(): number {

    return this.report?.employees.workingEmployees ?? 0;
  }

  get restingEmployees(): number {

    return this.report?.employees.restingEmployees ?? 0;
  }

  get onLeaveToday(): number {

    return this.report?.employees.onLeaveToday ?? 0;
  }

  // ==========================================
  // 14. MO POPUP CHI TIET BAO CAO
  // ==========================================

  openReport(type: ReportType): void {

    if (!this.report || this.loading) {
      return;
    }

    if (this.filtersChanged) {

      this.showError(
        'Vui lòng tạo báo cáo theo bộ lọc mới.'
      );

      return;
    }

    this.closeReport();

    this.selectedReport = type;

    this.employeeId = '';

    this.detailFromDate = this.report.fromDate;

    this.detailToDate = this.report.toDate;

    if (type === 'attendance' || type === 'leave') {

      this.applyDetailFilters();
    }
  }

  // ==========================================
  // 15. DONG POPUP
  // ==========================================

  closeReport(): void {

    this.detailSubscription?.unsubscribe();

    this.selectedReport = null;

    this.detailLoading = false;

    this.detailError = '';

    this.attendanceRows = [];

    this.leaveRows = [];

    this.detailPage = 1;

    this.detailTotalCount = 0;

    this.detailHasMore = false;

    this.appliedDetailFilter = null;
  }

  // ==========================================
  // 16. TIEU DE POPUP
  // ==========================================

  get reportTitle(): string {

    switch (this.selectedReport) {

      case 'employees':
        return 'Báo cáo nhân sự';

      case 'attendance':
        return 'Báo cáo chấm công';

      case 'leave':
        return 'Báo cáo nghỉ phép';

      default:
        return '';
    }
  }

  // ==========================================
  // 17. AP DUNG BO LOC CHI TIET - US 6.3
  // ==========================================

  applyDetailFilters(): void {

    this.detailSubscription?.unsubscribe();

    this.detailLoading = false;

    this.detailError = '';

    this.attendanceRows = [];

    this.leaveRows = [];

    this.detailPage = 1;

    this.detailTotalCount = 0;

    this.detailHasMore = false;

    this.appliedDetailFilter = null;

    if (!this.detailFromDate || !this.detailToDate) {

      this.detailError =
        'Vui lòng chọn đầy đủ khoảng thời gian.';

      return;
    }

    if (this.detailFromDate > this.detailToDate) {

      this.detailError =
        'Ngày bắt đầu không được lớn hơn ngày kết thúc.';

      return;
    }

    const start = Date.parse(this.detailFromDate);

    const end = Date.parse(this.detailToDate);

    const days = (end - start) / 86400000 + 1;

    if (!Number.isFinite(days) || days > 366) {

      this.detailError =
        'Vui lòng chọn khoảng thời gian hợp lệ, tối đa 366 ngày.';

      return;
    }

    this.appliedDetailFilter = {
      employeeId: this.employeeId,
      fromDate: this.detailFromDate,
      toDate: this.detailToDate
    };

    this.loadDetailPage(1);
  }

  // ==========================================
  // 18. DAT LAI BO LOC CHI TIET
  // ==========================================

  resetDetailFilters(): void {

    if (!this.report) {
      return;
    }

    this.employeeId = '';

    this.detailFromDate = this.report.fromDate;

    this.detailToDate = this.report.toDate;

    this.applyDetailFilters();
  }

  // ==========================================
  // 19. DIEU HUONG DU LIEU CHI TIET
  // ==========================================

  private loadDetailPage(page: number): void {

    if (!this.appliedDetailFilter) {
      return;
    }

    this.detailSubscription?.unsubscribe();

    this.detailError = '';

    this.attendanceRows = [];

    this.leaveRows = [];

    if (this.selectedReport === 'attendance') {

      this.loadAttendanceReport(page);

    } else if (this.selectedReport === 'leave') {

      this.loadLeaveReport(page);
    }
  }

  // ==========================================
  // 20. LAY BAO CAO CHAM CONG
  // ==========================================

  private loadAttendanceReport(page: number): void {

    const filter = this.appliedDetailFilter;

    if (!filter) {
      return;
    }

    this.detailLoading = true;

    this.detailSubscription = this.attendanceService
      .getReport({
        employeeId: filter.employeeId,
        fromDate: filter.fromDate,
        toDate: filter.toDate,
        page,
        pageSize: this.detailPageSize
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({

        next: result => {

          this.attendanceRows = result.items;

          this.detailPage = result.page;

          this.detailTotalCount = result.totalCount;

          this.detailHasMore = result.hasMore;

          this.detailLoading = false;

          this.cdr.markForCheck();
        },

        error: (error: HttpErrorResponse) => {

          this.handleDetailError(error);
        }
      });
  }

  // ==========================================
  // 21. LAY BAO CAO NGHI PHEP
  // ==========================================

  private loadLeaveReport(page: number): void {

    const filter = this.appliedDetailFilter;

    if (!filter) {
      return;
    }

    this.detailLoading = true;

    this.detailSubscription = this.leaveService
      .getAll(
        page,
        this.detailPageSize,
        filter.employeeId || undefined,
        filter.fromDate,
        filter.toDate
      )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({

        next: result => {

          this.leaveRows = result.items;

          this.detailPage = result.page;

          this.detailTotalCount = result.totalCount;

          this.detailHasMore = result.hasMore;

          this.detailLoading = false;

          this.cdr.markForCheck();
        },

        error: (error: HttpErrorResponse) => {

          this.handleDetailError(error);
        }
      });
  }

  // ==========================================
  // 22. XU LY LOI BAO CAO CHI TIET
  // ==========================================

  private handleDetailError(
    error: HttpErrorResponse
  ): void {

    this.detailLoading = false;

    this.detailError = this.getErrorMessage(error);

    this.detailTotalCount = 0;

    this.detailHasMore = false;

    this.attendanceRows = [];

    this.leaveRows = [];

    this.cdr.markForCheck();
  }

  // ==========================================
  // 23. PHAN TRANG
  // ==========================================

  get detailTotalPages(): number {

    return Math.max(
      1,
      Math.ceil(
        this.detailTotalCount / this.detailPageSize
      )
    );
  }

  changeDetailPage(page: number): void {

    if (
      this.detailLoading ||
      this.detailFiltersChanged ||
      page < 1 ||
      page > this.detailTotalPages ||
      page === this.detailPage
    ) {
      return;
    }

    this.loadDetailPage(page);
  }

  // ==========================================
  // 24. TRANG THAI CHAM CONG
  // ==========================================

  attendanceStatusText(
    status: ManagerAttendanceStatus
  ): string {

    switch (status) {

      case 'NotStarted':
        return 'Chưa đến ca';

      case 'NotCheckedIn':
        return 'Chưa check-in';

      case 'MissingCheckIn':
        return 'Thiếu check-in';

      case 'InProgress':
        return 'Đang làm việc';

      case 'MissingCheckOut':
        return 'Thiếu check-out';

      case 'Completed':
        return 'Hoàn thành';

      default:
        return 'Không xác định';
    }
  }

  attendanceStatusClass(
    status: ManagerAttendanceStatus
  ): string {

    switch (status) {

      case 'Completed':
        return 'status-success';

      case 'InProgress':
        return 'status-info';

      case 'MissingCheckIn':
      case 'MissingCheckOut':
        return 'status-danger';

      case 'NotCheckedIn':
        return 'status-warning';

      default:
        return 'status-default';
    }
  }

  // ==========================================
  // 25. KIEM TRA DI MUON
  // ==========================================

  isLate(row: ManagerAttendanceRow): boolean {

    if (row.isLate != null) {
      return row.isLate;
    }

    if (!row.checkedInAtUtc) {
      return false;
    }

    return Date.parse(row.checkedInAtUtc) >
      Date.parse(row.scheduledStartUtc);
  }

  // ==========================================
  // 26. TRANG THAI NGHI PHEP
  // ==========================================

  leaveStatusText(
    status: ManagerLeaveRequestStatus
  ): string {

    switch (status) {

      case 'Pending':
        return 'Chờ duyệt';

      case 'Approved':
        return 'Đã duyệt';

      case 'Rejected':
        return 'Đã từ chối';

      default:
        return 'Không xác định';
    }
  }

  leaveStatusClass(
    status: ManagerLeaveRequestStatus
  ): string {

    switch (status) {

      case 'Approved':
        return 'status-success';

      case 'Pending':
        return 'status-warning';

      case 'Rejected':
        return 'status-danger';

      default:
        return 'status-default';
    }
  }

  // ==========================================
  // 27. DINH DANG NGAY
  // ==========================================

  formatDate(value: string): string {

    if (!value) {
      return '—';
    }

    const [year, month, day] =
      value.substring(0, 10).split('-');

    return `${day}/${month}/${year}`;
  }

  // ==========================================
  // 28. DINH DANG GIO VIET NAM
  // ==========================================

  private readonly timeFormatter =
    new Intl.DateTimeFormat('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh',
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23'
    });

  private readonly dateTimeFormatter =
    new Intl.DateTimeFormat('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh',
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23'
    });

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

  formatDateTime(value: string | null): string {

    if (!value) {
      return '—';
    }

    const date = new Date(value);

    if (Number.isNaN(date.getTime())) {
      return '—';
    }

    return this.dateTimeFormatter.format(date);
  }

  // ==========================================
  // 29. XUAT BAO CAO NHAN SU CSV
  // ==========================================

  exportReport(): void {

    if (!this.report || !this.appliedFilter) {

      this.showError(
        'Chưa có dữ liệu để xuất báo cáo.'
      );

      return;
    }

    if (this.filtersChanged) {

      this.showError(
        'Vui lòng tạo báo cáo theo bộ lọc mới trước khi xuất.'
      );

      return;
    }

    const report = this.report;

    const employees = report.employees;

    const attendance = report.attendance;

    const leave = report.leave;

    const rows: (string | number)[][] = [

      ['BÁO CÁO NHÂN SỰ'],

      ['Từ ngày', this.formatDate(report.fromDate)],

      ['Đến ngày', this.formatDate(report.toDate)],

      [
        'Phòng ban',
        this.appliedFilter.department ||
          'Tất cả phòng ban'
      ],

      [],

      ['1. TỔNG QUAN NHÂN SỰ'],

      ['Chỉ tiêu', 'Số lượng'],

      ['Tổng nhân viên', employees.totalEmployees],

      ['Đang làm', employees.workingEmployees],

      ['Đang nghỉ', employees.restingEmployees],

      ['Nghỉ phép hôm nay', employees.onLeaveToday],

      ['Đang hoạt động', employees.activeEmployees],

      ['Ngừng hoạt động', employees.inactiveEmployees],

      ['Bị khóa', employees.lockedEmployees],

      ['Nhân viên mới', employees.newEmployees],

      [],

      ['2. BÁO CÁO CHẤM CÔNG'],

      ['Chỉ tiêu', 'Số lượng'],

      ['Tổng số ca', attendance.assignedShifts],

      ['Đã check-in', attendance.checkedInShifts],

      ['Hoàn thành', attendance.completedShifts],

      ['Đi trễ', attendance.lateCheckIns],

      ['Thiếu check-in', attendance.missingCheckIns],

      ['Thiếu check-out', attendance.missingCheckOuts],

      ['Tổng giờ làm việc', attendance.totalWorkingHours],

      [],

      ['3. BÁO CÁO NGHỈ PHÉP'],

      ['Chỉ tiêu', 'Số lượng'],

      ['Tổng số đơn', leave.totalRequests],

      ['Chờ duyệt', leave.pendingRequests],

      ['Đã duyệt', leave.approvedRequests],

      ['Từ chối', leave.rejectedRequests],

      [],

      ['4. THỐNG KÊ THEO PHÒNG BAN'],

      [
        'Phòng ban',
        'Tổng nhân viên',
        'Hoạt động',
        'Ngừng hoạt động',
        'Bị khóa',
        'Nhân viên mới'
      ]
    ];

    for (const item of report.departments) {

      rows.push([
        item.department,
        item.totalEmployees,
        item.activeEmployees,
        item.inactiveEmployees,
        item.lockedEmployees,
        item.newEmployees
      ]);
    }

    const csv = rows
      .map(row =>
        row.map(value =>
          this.escapeCsv(value)
        ).join(',')
      )
      .join('\r\n');

    const blob = new Blob(
      ['\uFEFF', csv],
      {
        type: 'text/csv;charset=utf-8;'
      }
    );

    const url = URL.createObjectURL(blob);

    const link = document.createElement('a');

    link.href = url;

    link.download =
      `Bao_cao_nhan_su_${report.fromDate}_${report.toDate}.csv`;

    document.body.appendChild(link);

    link.click();

    link.remove();

    setTimeout(() => {
      URL.revokeObjectURL(url);
    }, 1000);

    this.showSuccess(
      'Đã tạo file báo cáo nhân sự.'
    );
  }

  // ==========================================
  // 30. XU LY KY TU DAC BIET TRONG CSV
  // ==========================================

  private escapeCsv(
    value: string | number
  ): string {

    let text = String(value);

    if (
      typeof value === 'string' &&
      /^\s*[=+\-@]/.test(text)
    ) {
      text = "'" + text;
    }

    return '"' + text.replace(/"/g, '""') + '"';
  }

  // ==========================================
  // 31. XU LY LOI API
  // ==========================================

  private getErrorMessage(
    error: HttpErrorResponse
  ): string {

    if (error.status === 403) {

      return 'Bạn không có quyền xem báo cáo.';
    }

    if (error.status === 401) {

      return 'Phiên đăng nhập đã hết hạn.';
    }

    if (error.status === 0) {

      return 'Không thể kết nối đến máy chủ.';
    }

    if (typeof error.error?.message === 'string') {

      return error.error.message;
    }

    return 'Không thể tải dữ liệu báo cáo.';
  }

  // ==========================================
  // 32. THONG BAO THANH CONG
  // ==========================================

  private showSuccess(message: string): void {

    this.closeNotification();

    this.successMessage = message;

    this.autoHideNotification();
  }

  // ==========================================
  // 33. THONG BAO LOI
  // ==========================================

  private showError(message: string): void {

    this.closeNotification();

    this.errorMessage = message;

    this.autoHideNotification();
  }

  // ==========================================
  // 34. TU DONG AN THONG BAO
  // ==========================================

  private autoHideNotification(): void {

    this.notificationTimer = setTimeout(() => {

      this.closeNotification();

      this.cdr.markForCheck();

    }, 3500);
  }

  // ==========================================
  // 35. DONG THONG BAO
  // ==========================================

  closeNotification(): void {

    clearTimeout(this.notificationTimer);

    this.successMessage = '';

    this.errorMessage = '';
  }
}