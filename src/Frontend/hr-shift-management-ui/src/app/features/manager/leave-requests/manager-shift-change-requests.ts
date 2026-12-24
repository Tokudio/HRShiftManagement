import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ManagerShiftChangeRequestItem,
  ManagerShiftChangeRequestPage,
  ManagerShiftChangeStatus
} from '../../../core/models/manager-shift-change-request.model';
import { ManagerShiftChangeRequestService } from '../../../core/services/manager-shift-change-request.service';
import { Shift, ShiftService } from '../../../core/services/shift.service';
import { formatVietnamTime } from '../../../shared/time/vietnam-time';

@Component({
  selector: 'app-manager-shift-change-requests',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './manager-shift-change-requests.html',
  styleUrl: './manager-shift-change-requests.scss'
})
export class ManagerShiftChangeRequests implements OnInit {
  private readonly service = inject(ManagerShiftChangeRequestService);
  private readonly shiftService = inject(ShiftService);

  readonly report = signal<ManagerShiftChangeRequestPage | null>(null);
  readonly shifts = signal<Shift[]>([]);
  readonly loading = signal(false);
  readonly savingId = signal<string | null>(null);
  readonly errorMessage = signal('');
  readonly successMessage = signal('');
  readonly dialogError = signal('');

  statusFilter: ManagerShiftChangeStatus | 'All' = 'All';
  page = 1;
  readonly pageSize = 20;

  // Approve modal state
  readonly approvingItem = signal<ManagerShiftChangeRequestItem | null>(null);
  selectedNewShiftId = '';
  selectedNewWorkDate = '';

  // Reject modal state
  readonly rejectingItem = signal<ManagerShiftChangeRequestItem | null>(null);
  rejectionReason = '';

  ngOnInit(): void {
    this.loadShifts();
    this.loadRequests(1);
  }

  loadShifts(): void {
    this.shiftService.getAll().subscribe({
      next: (list) => this.shifts.set(list),
      error: () => this.shifts.set([])
    });
  }

  loadRequests(page = 1): void {
    this.page = page;
    this.loading.set(true);
    this.errorMessage.set('');

    this.service.getRequests(this.statusFilter, null, page, this.pageSize).subscribe({
      next: (res) => {
        this.report.set(res);
        this.loading.set(false);
      },
      error: () => {
        this.loading.set(false);
        this.errorMessage.set('Không thể tải danh sách yêu cầu đổi ca.');
      }
    });
  }

  applyFilter(): void {
    this.successMessage.set('');
    this.loadRequests(1);
  }

  openApproveDialog(item: ManagerShiftChangeRequestItem): void {
    this.approvingItem.set(item);
    this.selectedNewShiftId = '';
    this.selectedNewWorkDate = item.workDate;
    this.dialogError.set('');
    this.successMessage.set('');
  }

  closeApproveDialog(): void {
    this.approvingItem.set(null);
    this.dialogError.set('');
  }

  confirmApprove(): void {
    const item = this.approvingItem();
    if (!item || this.savingId()) return;

    this.savingId.set(item.id);
    this.dialogError.set('');

    const payload = this.selectedNewShiftId
      ? {
          newShiftId: this.selectedNewShiftId,
          newWorkDate: this.selectedNewWorkDate || item.workDate
        }
      : {};

    this.service.approve(item.id, payload).subscribe({
      next: () => {
        this.savingId.set(null);
        this.approvingItem.set(null);
        this.successMessage.set('Đã phê duyệt yêu cầu đổi ca và cập nhật lịch làm việc.');
        this.loadRequests(this.page);
      },
      error: (err) => {
        this.savingId.set(null);
        this.dialogError.set(err?.error?.message || 'Không thể phê duyệt yêu cầu đổi ca.');
      }
    });
  }

  openRejectDialog(item: ManagerShiftChangeRequestItem): void {
    this.rejectingItem.set(item);
    this.rejectionReason = '';
    this.dialogError.set('');
    this.successMessage.set('');
  }

  closeRejectDialog(): void {
    this.rejectingItem.set(null);
    this.dialogError.set('');
  }

  confirmReject(): void {
    const item = this.rejectingItem();
    if (!item || this.savingId()) return;

    const trimmed = this.rejectionReason.trim();
    if (!trimmed) {
      this.dialogError.set('Vui lòng nhập lý do từ chối.');
      return;
    }

    this.savingId.set(item.id);
    this.dialogError.set('');

    this.service.reject(item.id, trimmed).subscribe({
      next: () => {
        this.savingId.set(null);
        this.rejectingItem.set(null);
        this.successMessage.set('Đã từ chối yêu cầu đổi ca.');
        this.loadRequests(this.page);
      },
      error: (err) => {
        this.savingId.set(null);
        this.dialogError.set(err?.error?.message || 'Không thể từ chối yêu cầu đổi ca.');
      }
    });
  }

  formatDate(dateStr: string): string {
    const [y, m, d] = dateStr.split('-');
    return y && m && d ? `${d}/${m}/${y}` : dateStr;
  }

  formatDateTime(iso: string): string {
    return formatVietnamTime(iso);
  }

  statusLabel(status: string): string {
    if (status === 'Pending') return 'Chờ duyệt';
    if (status === 'Approved') return 'Đã duyệt';
    if (status === 'Rejected') return 'Từ chối';
    return status;
  }
}

