import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize, Observable, Subject, Subscription, takeUntil, tap } from 'rxjs';
import { AttendanceHistory, CurrentAttendance } from '../../core/models/attendance.model';
import { AttendanceService } from '../../core/services/attendance.service';
import { WorkspaceIcon } from '../../shared/workspace-icon/workspace-icon';
import {
  formatAttendanceTime,
  formatScheduledHours,
  formatVietnamDate,
  formatWorkDate,
  formatWorkingMinutes,
} from './attendance-format';

@Component({
  selector: 'app-attendance',
  imports: [WorkspaceIcon],
  templateUrl: './attendance.html',
  styleUrl: './attendance.scss',
  host: { '(window:storage)': 'onStorageChange($event)' },
})
export class Attendance {
  private readonly api = inject(AttendanceService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly sessionToken = localStorage.getItem('access_token');
  private readonly sessionEnded = new Subject<void>();
  private historyRequest?: Subscription;
  private currentRefreshTimer?: number;
  private historyPage = 1;

  readonly current = signal<CurrentAttendance | null>(null);
  readonly history = signal<AttendanceHistory | null>(null);
  readonly selectedShiftId = signal('');
  readonly today = signal(formatVietnamDate(new Date()));
  readonly currentLoading = signal(false);
  readonly historyLoading = signal(false);
  readonly saving = signal<'check-in' | 'check-out' | null>(null);
  readonly currentError = signal('');
  readonly historyError = signal('');
  readonly actionError = signal('');
  readonly success = signal('');
  readonly sessionChanged = signal(false);

  readonly openAttendance = computed(() => this.current()?.openAttendance ?? null);
  readonly lastAttendance = computed(() => this.current()?.lastCheckedOutAttendance ?? null);
  readonly eligibleShifts = computed(() => this.current()?.eligibleShifts ?? []);
  readonly selectedShift = computed(() =>
    this.eligibleShifts().find(shift => shift.shiftAssignmentId === this.selectedShiftId()),
  );
  readonly session = computed(() => this.openAttendance() ?? this.lastAttendance());
  readonly displayedShift = computed(() =>
    this.openAttendance() ?? this.selectedShift() ?? (this.eligibleShifts().length ? null : this.lastAttendance()),
  );
  readonly blocked = computed(() => this.currentLoading() || !!this.saving() || !!this.currentError());
  readonly canCheckIn = computed(() => !this.blocked() && !this.openAttendance() && !!this.selectedShift());
  readonly canCheckOut = computed(() => !this.blocked() && this.openAttendance()?.status === 'CheckedIn');

  readonly workDate = formatWorkDate;
  readonly hours = formatScheduledHours;
  readonly timestamp = formatAttendanceTime;
  readonly duration = formatWorkingMinutes;

  constructor() {
    this.destroyRef.onDestroy(() => this.clearCurrentRefresh());
    this.refresh();
  }

  refresh(): void {
    if (this.saving() || this.currentLoading() || !this.confirmSession()) return;
    this.loadCurrent();
    this.loadHistory(this.historyPage);
  }

  selectShift(id: string): void {
    this.selectedShiftId.set(id);
  }

  checkIn(): void {
    const shift = this.selectedShift();
    if (this.canCheckIn() && shift) this.mutate('check-in', shift.shiftAssignmentId);
  }

  checkOut(): void {
    const open = this.openAttendance();
    if (this.canCheckOut() && open) this.mutate('check-out', open.shiftAssignmentId);
  }

  changePage(page: number): void {
    if (!this.saving() && !this.historyLoading() && page >= 1) this.loadHistory(page);
  }

  retryHistory(): void {
    this.changePage(this.historyPage);
  }

  onStorageChange(event: StorageEvent): void {
    if (event.key === 'access_token' || event.key === null) this.confirmSession();
  }

  private loadCurrent(): void {
    if (!this.confirmSession()) return;
    this.clearCurrentRefresh();
    this.today.set(formatVietnamDate(new Date()));
    this.currentLoading.set(true);
    this.currentError.set('');
    this.inSession(this.api.getCurrent()).pipe(finalize(() => this.currentLoading.set(false))).subscribe({
      next: result => {
        this.current.set(result);
        if (!this.selectedShift()) {
          this.selectedShiftId.set(result.eligibleShifts.length === 1 ? result.eligibleShifts[0].shiftAssignmentId : '');
        }
        this.scheduleCurrentRefresh(result);
      },
      error: (error: HttpErrorResponse) => {
        if (error.status === 401 || error.status === 403) this.current.set(null);
        this.currentError.set(errorMessage(error, 'Không tải được trạng thái chấm công.'));
      },
    });
  }

  private scheduleCurrentRefresh(result: CurrentAttendance): void {
    if (!result.nextCheckInTransitionUtc || !result.serverTimeUtc) return;
    // Dùng mốc do Backend trả về để tránh lệch đồng hồ của trình duyệt.
    const delay = Date.parse(result.nextCheckInTransitionUtc) - Date.parse(result.serverTimeUtc);
    if (delay >= 0 && Number.isFinite(delay)) {
      this.currentRefreshTimer = window.setTimeout(() => this.refreshAtTransition(), Math.max(1, delay));
    }
  }

  private refreshAtTransition(): void {
    this.currentRefreshTimer = undefined;
    if (!this.confirmSession()) return;
    if (this.saving()) {
      this.currentRefreshTimer = window.setTimeout(() => this.refreshAtTransition(), 250);
      return;
    }
    this.loadCurrent();
  }

  private clearCurrentRefresh(): void {
    window.clearTimeout(this.currentRefreshTimer);
    this.currentRefreshTimer = undefined;
  }

  private loadHistory(page: number): void {
    if (!this.confirmSession()) return;
    this.historyRequest?.unsubscribe();
    this.historyPage = page;
    this.historyLoading.set(true);
    this.historyError.set('');
    this.historyRequest = this.inSession(this.api.getHistory(page, 20))
      .pipe(finalize(() => this.historyLoading.set(false)))
      .subscribe({
        next: result => this.history.set(result),
        error: (error: HttpErrorResponse) => {
          this.history.set(null);
          this.historyError.set(errorMessage(error, 'Không tải được lịch sử chấm công.'));
        },
      });
  }

  private mutate(action: 'check-in' | 'check-out', shiftAssignmentId: string): void {
    if (this.blocked() || !this.confirmSession()) return;
    this.saving.set(action);
    this.actionError.set('');
    this.success.set('');
    const request = action === 'check-in' ? this.api.checkIn(shiftAssignmentId) : this.api.checkOut(shiftAssignmentId);

    this.inSession(request).pipe(finalize(() => this.saving.set(null))).subscribe({
      next: record => {
        this.current.set({
          openAttendance: action === 'check-in' ? record : null,
          eligibleShifts: [],
          lastCheckedOutAttendance:
            action === 'check-out' ? record : this.lastAttendance(),
          checkInNotice: null,
        });
        this.success.set(action === 'check-in' ? 'Check-in thành công.' : 'Check-out thành công.');
        this.loadCurrent();
        this.loadHistory(1);
      },
      error: (error: HttpErrorResponse) => {
        const fallback = action === 'check-in' ? 'Không thực hiện được Check-in.' : 'Không thực hiện được Check-out.';
        this.actionError.set(errorMessage(error, fallback));
        // Xác minh trạng thái bằng GET nếu phân công đã đổi hoặc kết quả POST chưa xác định.
        if (error.status === 0 || error.status === 404 || error.status === 409 || error.status >= 500) {
          this.loadCurrent();
          this.loadHistory(1);
        } else if (error.status === 401 || error.status === 403) {
          this.clearCurrentRefresh();
          this.current.set(null);
          this.history.set(null);
          this.historyRequest?.unsubscribe();
        }
      },
    });
  }

  private inSession<T>(request: Observable<T>): Observable<T> {
    return request.pipe(
      tap({ next: () => this.confirmSession(), error: () => this.confirmSession() }),
      takeUntil(this.sessionEnded),
      takeUntilDestroyed(this.destroyRef),
    );
  }

  private confirmSession(): boolean {
    if (this.sessionChanged()) return false;
    if (this.sessionToken && this.sessionToken === localStorage.getItem('access_token')) return true;

    this.sessionChanged.set(true);
    this.clearCurrentRefresh();
    this.current.set(null);
    this.history.set(null);
    this.selectedShiftId.set('');
    this.sessionEnded.next();
    return false;
  }
}

function errorMessage(
  error: HttpErrorResponse,
  fallback: string
): string {
  switch (error.status) {
    case 0:
      return 'Mất kết nối với máy chủ.';

    case 400:
      return 'Dữ liệu gửi đi không hợp lệ.';

    case 401:
      return 'Phiên đăng nhập đã hết hạn.';

    case 403:
      return 'Bạn không có quyền chấm công.';

    case 404:
      return 'Bạn chưa được phân công vào ca này.';

    case 409:
      return 'Trạng thái chấm công đã thay đổi. Vui lòng kiểm tra trạng thái mới trước khi thao tác lại.';

    default:
      return error.status >= 500
        ? 'Máy chủ gặp lỗi. Vui lòng thử lại.'
        : fallback;
  }
}

