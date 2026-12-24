import { HttpErrorResponse } from '@angular/common/http';

import {
  ChangeDetectorRef,
  Component,
  DestroyRef,
  OnInit,
  inject
} from '@angular/core';

import { FormsModule } from '@angular/forms';

import {
  takeUntilDestroyed
} from '@angular/core/rxjs-interop';

import { firstValueFrom } from 'rxjs';

import {
  ManagerLeaveRequestItem,
  ManagerLeaveRequestPage,
  ManagerLeaveRequestStatus
} from '../../../core/models/manager-leave-request.model';

import {
  ManagerLeaveRequestService
} from '../../../core/services/manager-leave-request.service';

import {
  formatVietnamTime
} from '../../../shared/time/vietnam-time';
import { ManagerShiftChangeRequests } from './manager-shift-change-requests';

// ==========================================
// US 4.2 - MANAGER DUYET / TU CHOI DON NGHI & DOI CA
// ==========================================

@Component({
  selector: 'app-manager-leave-requests',
  standalone: true,
  imports: [FormsModule, ManagerShiftChangeRequests],
  templateUrl: './manager-leave-requests.html',
  styleUrl: './manager-leave-requests.scss'
})
export class ManagerLeaveRequests implements OnInit {
  activeTab: 'leave' | 'shift-change' = 'leave';

  private readonly service =
    inject(ManagerLeaveRequestService);

  private readonly cdr =
    inject(ChangeDetectorRef);

  private readonly destroyRef =
    inject(DestroyRef);

  // ==========================================
  // 1. DU LIEU DANH SACH
  // ==========================================

  report: ManagerLeaveRequestPage | null = null;

  private allItems: ManagerLeaveRequestItem[] = [];

  loading = false;

  errorMessage = '';
  successMessage = '';
  actionError = '';

  // ==========================================
  // 2. BO LOC
  // ==========================================

  // Mac dinh hien thi TAT CA don
  statusFilter: ManagerLeaveRequestStatus | 'All' =
    'All';

  employeeFilter = '';

  employees: {
    id: string;
    fullName: string;
  }[] = [];

  // ==========================================
  // 3. PHAN TRANG
  // ==========================================

  page = 1;

  readonly pageSize = 20;

  get totalPages(): number {
    return Math.max(
      1,
      Math.ceil(
        (this.report?.totalCount ?? 0) / this.pageSize
      )
    );
  }

  // ==========================================
  // 4. TRANG THAI XU LY
  // ==========================================

  savingId: string | null = null;

  approvingRequest: ManagerLeaveRequestItem | null =
    null;

  rejectingRequest: ManagerLeaveRequestItem | null =
    null;

  rejectionReason = '';

  readonly maxReasonLength = 1000;

  // ==========================================
  // 5. KHOI TAO
  // ==========================================

  ngOnInit(): void {
    void this.loadRequests();
  }

  // ==========================================
  // 6. TAI TAT CA DON NGHI PHEP TU BACKEND
  // ==========================================

  async loadRequests(): Promise<void> {

    if (this.loading || this.savingId) {
      return;
    }

    this.loading = true;
    this.errorMessage = '';
    this.cdr.markForCheck();

    try {

      const allRequests: ManagerLeaveRequestItem[] = [];

      let apiPage = 1;

      // API gio tra ve tat ca trang thai
      // Moi lan lay toi da 100 don
      while (true) {

        const response = await firstValueFrom(
          this.service.getAll(apiPage, 100)
            .pipe(takeUntilDestroyed(this.destroyRef))
        );

        if (this.destroyRef.destroyed) {
          return;
        }

        allRequests.push(...response.items);

        if (!response.hasMore ||
            response.items.length === 0) {
          break;
        }

        apiPage++;
      }

      this.allItems = allRequests;

      // Tao dropdown nhan vien
      this.buildEmployeeOptions();

      // Loc va sap xep lai
      this.applyLocalFilters();

    } catch (error) {

      if (this.destroyRef.destroyed) {
        return;
      }

      this.errorMessage = this.getErrorMessage(
        error,
        'Không thể tải danh sách đơn nghỉ phép.'
      );

    } finally {

      if (!this.destroyRef.destroyed) {
        this.loading = false;
        this.cdr.markForCheck();
      }
    }
  }

  // ==========================================
  // 7. TAO DANH SACH NHAN VIEN
  // ==========================================

  private buildEmployeeOptions(): void {

    const unique = new Map<string, string>();

    for (const item of this.allItems) {
      unique.set(
        item.employeeId,
        item.employeeName
      );
    }

    this.employees = Array.from(
      unique,
      ([id, fullName]) => ({
        id,
        fullName
      })
    ).sort((a, b) =>
      a.fullName.localeCompare(b.fullName, 'vi')
    );
  }

  // ==========================================
  // 8. NUT LOC
  // ==========================================

  applyFilters(): void {

    this.page = 1;

    this.applyLocalFilters();
  }

  // ==========================================
  // 9. LOC VA SAP XEP
  // ==========================================

  private applyLocalFilters(): void {

    let filtered = [...this.allItems];

    // Loc trang thai
    if (this.statusFilter !== 'All') {

      filtered = filtered.filter(
        item => item.status === this.statusFilter
      );
    }

    // Loc nhan vien
    if (this.employeeFilter) {

      filtered = filtered.filter(
        item => item.employeeId === this.employeeFilter
      );
    }

    // UU TIEN:
    // 0 = Cho duyet
    // 1 = Da duyet
    // 2 = Da tu choi

    const statusOrder: Record<string, number> = {
      Pending: 0,
      Approved: 1,
      Rejected: 2
    };

    filtered.sort((a, b) => {

      const priorityA =
        statusOrder[a.status] ?? 3;

      const priorityB =
        statusOrder[b.status] ?? 3;

      // Don cho duyet luon len tren
      if (priorityA !== priorityB) {
        return priorityA - priorityB;
      }

      // Trong cung trang thai:
      // Don moi gui nhat len truoc
      const dateDifference =
        new Date(b.createdAt).getTime() -
        new Date(a.createdAt).getTime();

      if (dateDifference !== 0) {
        return dateDifference;
      }

      return a.id.localeCompare(b.id);
    });

    // Phan trang
    const totalCount = filtered.length;

    const totalPages = Math.max(
      1,
      Math.ceil(totalCount / this.pageSize)
    );

    if (this.page > totalPages) {
      this.page = totalPages;
    }

    const start = (this.page - 1) * this.pageSize;

    const items = filtered.slice(
      start,
      start + this.pageSize
    );

    this.report = {
      items,
      totalCount,
      page: this.page,
      pageSize: this.pageSize,
      hasMore: start + this.pageSize < totalCount
    };

    this.cdr.markForCheck();
  }

  // ==========================================
  // 10. CHUYEN TRANG
  // ==========================================

  changePage(nextPage: number): void {

    if (
      this.loading ||
      this.savingId ||
      nextPage < 1 ||
      nextPage > this.totalPages
    ) {
      return;
    }

    this.page = nextPage;

    this.applyLocalFilters();
  }

  // ==========================================
  // 11. MO POPUP PHE DUYET
  // ==========================================

  openApprove(
    request: ManagerLeaveRequestItem
  ): void {

    if (
      this.loading ||
      this.savingId ||
      request.status !== 'Pending'
    ) {
      return;
    }

    this.approvingRequest = request;
    this.rejectingRequest = null;

    this.actionError = '';
    this.successMessage = '';
  }

  // ==========================================
  // 12. XAC NHAN PHE DUYET
  // ==========================================

  confirmApprove(): void {

    const request = this.approvingRequest;

    if (!request || this.savingId) {
      return;
    }

    this.savingId = request.id;
    this.actionError = '';

    this.service.approve(request.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({

        next: response => {

          this.savingId = null;
          this.approvingRequest = null;

          // Quan trong:
          // Khong xoa don khoi danh sach!
          // Cap nhat trang thai theo Backend.
          this.updateLocalRequest(response.request);

          // Hien thi tat ca sau khi duyet
          this.statusFilter = 'All';

          // Ve trang dau de sap xep lai
          this.page = 1;

          this.successMessage =
            'Đã duyệt đơn nghỉ phép thành công. ' +
            `Đã gỡ ${response.removedShiftAssignments} ` +
            'phân công ca trùng thời gian nghỉ.';

          // Don Approved se duoc sap xuong duoi
          this.applyLocalFilters();

          // Dong bo lai voi database
          void this.loadRequests();

          this.cdr.markForCheck();
        },

        error: (error: HttpErrorResponse) => {

          this.savingId = null;

          this.actionError = this.getErrorMessage(
            error,
            'Không thể phê duyệt đơn nghỉ phép.'
          );

          this.cdr.markForCheck();
        }
      });
  }

  // ==========================================
  // 13. MO POPUP TU CHOI
  // ==========================================

  openReject(
    request: ManagerLeaveRequestItem
  ): void {

    if (
      this.loading ||
      this.savingId ||
      request.status !== 'Pending'
    ) {
      return;
    }

    this.rejectingRequest = request;
    this.approvingRequest = null;

    this.rejectionReason = '';
    this.actionError = '';
    this.successMessage = '';
  }

  // ==========================================
  // 14. KIEM TRA LY DO TU CHOI
  // ==========================================

  get rejectionReasonLength(): number {
    return this.rejectionReason.trim().length;
  }

  get canReject(): boolean {

    const length = this.rejectionReasonLength;

    return (
      this.rejectingRequest !== null &&
      this.savingId === null &&
      length > 0 &&
      length <= this.maxReasonLength
    );
  }

  // ==========================================
  // 15. XAC NHAN TU CHOI
  // ==========================================

  confirmReject(): void {

    const request = this.rejectingRequest;

    if (!request || this.savingId) {
      return;
    }

    const reason = this.rejectionReason.trim();

    if (!reason) {
      this.actionError =
        'Vui lòng nhập lý do từ chối.';
      return;
    }

    if (reason.length > this.maxReasonLength) {
      this.actionError =
        'Lý do từ chối không được vượt quá 1000 ký tự.';
      return;
    }

    this.savingId = request.id;
    this.actionError = '';

    this.service.reject(request.id, reason)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({

        next: response => {

          this.savingId = null;
          this.rejectingRequest = null;
          this.rejectionReason = '';

          // Giu lai don Rejected
          this.updateLocalRequest(response.request);

          this.statusFilter = 'All';
          this.page = 1;

          this.successMessage =
            'Đã từ chối đơn nghỉ phép và lưu lý do từ chối.';

          this.applyLocalFilters();

          void this.loadRequests();

          this.cdr.markForCheck();
        },

        error: (error: HttpErrorResponse) => {

          this.savingId = null;

          this.actionError = this.getErrorMessage(
            error,
            'Không thể từ chối đơn nghỉ phép.'
          );

          this.cdr.markForCheck();
        }
      });
  }

  // ==========================================
  // 16. CAP NHAT DON TAI FRONTEND
  // ==========================================

  private updateLocalRequest(
    updated: ManagerLeaveRequestItem
  ): void {

    // Thay doi trang thai don, KHONG xoa don
    const index = this.allItems.findIndex(
      item => item.id === updated.id
    );

    if (index >= 0) {
      this.allItems[index] = updated;
    } else {
      this.allItems.push(updated);
    }

    this.buildEmployeeOptions();
  }

  // ==========================================
  // 17. DONG POPUP
  // ==========================================

  closeDialog(): void {

    if (this.savingId) {
      return;
    }

    this.approvingRequest = null;
    this.rejectingRequest = null;

    this.rejectionReason = '';
    this.actionError = '';
  }

  // ==========================================
  // 18. DINH DANG THOI GIAN
  // ==========================================

  formatTime(value: string): string {

    if (!value) {
      return '—';
    }

    return formatVietnamTime(value);
  }

  // ==========================================
  // 19. TEN TRANG THAI
  // ==========================================

  statusLabel(status: string): string {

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

  // ==========================================
  // 20. XU LY LOI API
  // ==========================================

  private getErrorMessage(
    error: unknown,
    fallback: string
  ): string {

    if (error instanceof HttpErrorResponse) {

      if (
        error.error &&
        typeof error.error.message === 'string'
      ) {
        return error.error.message;
      }

      if (error.status === 401) {
        return 'Phiên đăng nhập hết hạn. Vui lòng đăng nhập lại.';
      }

      if (error.status === 403) {
        return 'Bạn không có quyền xử lý đơn nghỉ phép.';
      }

      if (error.status === 409) {
        return 'Đơn đã được xử lý hoặc có xung đột dữ liệu.';
      }
    }

    return fallback;
  }
}
