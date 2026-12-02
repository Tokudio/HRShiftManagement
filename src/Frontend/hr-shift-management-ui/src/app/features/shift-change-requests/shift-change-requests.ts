import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize, Observable, Subject, Subscription, takeUntil, tap } from 'rxjs';
import { CreateShiftChangeRequest, ShiftChangeRequest, ShiftChangeRequestPage } from '../../core/models/shift-change-request.model';
import { MyScheduleService } from '../../core/services/my-schedule.service';
import { ShiftChangeRequestService } from '../../core/services/shift-change-request.service';
import { RequestTabs } from '../../shared/request-tabs/request-tabs';
import { WorkspaceIcon } from '../../shared/workspace-icon/workspace-icon';
import { formatVietnamTime } from '../../shared/time/vietnam-time';
import { currentWorkWeek, formatWorkDate, isNonEmptyGuid, scheduleOption, ScheduleOption, workWeek, WorkWeek } from './shift-change-time';

const reasonLimit = 1000;
const maxPage = 1_000_000;

@Component({
  selector: 'app-shift-change-requests',
  imports: [ReactiveFormsModule, RouterLink, RequestTabs, WorkspaceIcon],
  templateUrl: './shift-change-requests.html',
  styleUrl: './shift-change-requests.scss',
  host: { '(window:storage)': 'onStorageChange($event)' },
})
export class ShiftChangeRequests {
  private readonly api = inject(ShiftChangeRequestService);
  private readonly mySchedule = inject(MyScheduleService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly sessionToken = localStorage.getItem('access_token');
  private readonly sessionUser = localStorage.getItem('user');
  private readonly sessionEnded = new Subject<void>();
  private scheduleRequest?: Subscription;
  private historyRequest?: Subscription;
  private historyPage = 1;

  readonly form = inject(FormBuilder).nonNullable.group({
    shiftAssignmentId: '',
    reason: ['', validateReason],
  });
  readonly reasonLimit = reasonLimit;
  readonly maxPage = maxPage;
  readonly week = signal(currentWorkWeek());
  readonly schedule = signal<ScheduleOption[] | null>(null);
  readonly history = signal<ShiftChangeRequestPage | null>(null);
  readonly scheduleLoading = signal(false);
  readonly historyLoading = signal(false);
  readonly saving = signal(false);
  readonly scheduleError = signal('');
  readonly historyError = signal('');
  readonly actionError = signal('');
  readonly accessError = signal('');
  readonly success = signal(false);
  readonly review = signal<'required' | 'ready' | null>(null);
  readonly showTime = formatVietnamTime;
  readonly showDate = formatWorkDate;

  constructor() {
    this.reloadSchedule();
    this.loadHistory(1);
  }

  get selectedShift(): ScheduleOption | undefined {
    return this.schedule()?.find(item => item.shiftAssignmentId === this.form.controls.shiftAssignmentId.value);
  }

  get reasonLength(): number {
    return this.form.controls.reason.value.trim().length;
  }

  get assignmentError(): string {
    return this.form.controls.shiftAssignmentId.touched ? this.assignmentIssue() : '';
  }

  get reasonError(): string {
    const control = this.form.controls.reason;
    if (!control.touched) return '';
    if (control.hasError('required')) return 'Vui lòng nhập lý do đổi ca.';
    return control.hasError('maxlength') ? 'Lý do tối đa 1.000 ký tự sau khi bỏ khoảng trắng đầu và cuối.' : '';
  }

  moveWeek(direction: number): void {
    this.setWeek(workWeek(this.week().from, direction));
  }

  chooseWeek(value: string): void {
    this.setWeek(workWeek(value));
  }

  hasStarted(option: ScheduleOption): boolean {
    return option.start.getTime() <= Date.now();
  }

  reloadSchedule(): void {
    if (!this.confirmSession()) return;
    this.scheduleRequest?.unsubscribe();
    this.form.controls.shiftAssignmentId.reset();
    this.schedule.set(null);
    this.scheduleError.set('');
    this.scheduleLoading.set(true);
    const { from, to } = this.week();
    this.scheduleRequest = this.inSession(this.mySchedule.getMySchedule(from, to))
      .pipe(finalize(() => this.scheduleLoading.set(false)))
      .subscribe({
        next: rows => {
          if (!Array.isArray(rows)) {
            this.scheduleError.set('Dữ liệu phân công trong tuần chưa khả dụng. Hãy thử tải lại lịch.');
            return;
          }
          const choices = rows
            .map(scheduleOption)
            .filter((item): item is ScheduleOption => item !== null && item.workDate >= from && item.workDate <= to);
          if (choices.length !== rows.length) {
            this.scheduleError.set('Dữ liệu phân công trong tuần chưa khả dụng. Hãy thử tải lại lịch.');
            return;
          }
          this.schedule.set(choices);
        },
        error: (error: HttpErrorResponse) => {
          if (!this.handleAccessError(error)) {
            this.scheduleError.set('Không tải được lịch làm việc. Hãy thử tải lại lịch.');
          }
        },
      });
  }

  submit(): void {
    if (this.saving() || this.review() || this.scheduleLoading() || !this.confirmSession()) return;

    this.success.set(false);
    this.actionError.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid || this.assignmentIssue()) return;

    const values = this.form.getRawValue();
    const request = { shiftAssignmentId: values.shiftAssignmentId, reason: values.reason.trim() };
    this.saving.set(true);
    this.inSession(this.api.create(request))
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: response => {
          if (response.status !== 201 || !isCreatedRequest(response.body, request)) {
            this.reviewUnconfirmedResult();
            return;
          }
          this.form.reset();
          this.success.set(true);
          this.loadHistory(1);
        },
        error: (error: HttpErrorResponse) => this.handleSubmitError(error),
      });
  }

  changePage(page: number): void {
    if (!this.historyLoading() && !this.saving() && page >= 1 && page <= maxPage) this.loadHistory(page);
  }

  retryHistory(): void {
    this.changePage(this.review() === 'required' ? 1 : this.historyPage);
  }

  confirmReview(): void {
    if (this.review() !== 'ready' || this.historyLoading() || !this.confirmSession()) return;
    this.review.set(null);
    this.actionError.set('');
  }

  statusText(status: string): string {
    switch (status) {
      case 'Pending': return 'Chờ duyệt';
      case 'Approved': return 'Đã duyệt';
      case 'Rejected': return 'Từ chối';
      default: return 'Không rõ';
    }
  }

  onStorageChange(event: StorageEvent): void {
    if (event.key === null || event.key === 'access_token' || event.key === 'user') this.confirmSession();
  }

  private setWeek(next: WorkWeek | null): void {
    if (!next || next.from === this.week().from || this.saving() || !this.confirmSession()) return;
    this.week.set(next);
    this.reloadSchedule();
  }

  private assignmentIssue(): string {
    const id = this.form.controls.shiftAssignmentId.value;
    if (!id) return 'Vui lòng chọn ca làm việc.';
    const selection = this.selectedShift;
    if (!isNonEmptyGuid(id) || !selection) return 'Hãy chọn một phân công trong tuần đang xem.';
    return this.hasStarted(selection) ? 'Ca đã bắt đầu hoặc đã kết thúc.' : '';
  }

  private loadHistory(page: number): void {
    if (!this.confirmSession()) return;
    this.historyRequest?.unsubscribe();
    this.historyPage = page;
    this.historyLoading.set(true);
    this.historyError.set('');
    this.historyRequest = this.inSession(this.api.getMyRequests(page))
      .pipe(finalize(() => this.historyLoading.set(false)))
      .subscribe({
        next: result => {
          this.history.set(result);
          if (page === 1 && this.review() === 'required') this.review.set('ready');
        },
        error: (error: HttpErrorResponse) => {
          if (this.handleAccessError(error)) return;
          this.history.set(null);
          if (this.review()) this.review.set('required');
          this.historyError.set(error.status === 0
            ? 'Mất kết nối. Hãy thử tải lại danh sách.'
            : 'Không tải được danh sách yêu cầu đổi ca.');
        },
      });
  }

  private handleSubmitError(error: HttpErrorResponse): void {
    if (this.handleAccessError(error)) return;

    switch (error.status) {
      case 400:
        this.actionError.set('Dữ liệu yêu cầu không hợp lệ. Hãy kiểm tra lại ca và lý do.');
        break;
      case 404:
        this.actionError.set('Ca đã chọn không còn khả dụng. Hãy chọn lại ca làm việc.');
        this.reloadSchedule();
        break;
      case 409:
        // Backend hiện chỉ trả message. Không suy đoán nguyên nhân từ nội dung chuỗi.
        this.actionError.set('Ca đã chọn không còn đủ điều kiện. Hãy kiểm tra lại lịch và yêu cầu đã gửi.');
        this.reloadSchedule();
        this.loadHistory(1);
        break;
      default:
        if (error.status === 0 || error.status >= 500) {
          this.reviewUnconfirmedResult(error.status);
        } else {
          this.actionError.set('Chưa thể gửi yêu cầu đổi ca. Hãy kiểm tra và thử lại.');
        }
    }
  }

  private reviewUnconfirmedResult(status?: number): void {
    const prefix = status === 503 ? 'Hệ thống đang bận. ' : status === 0 ? 'Mất kết nối. ' : '';
    this.actionError.set(prefix + 'Chưa xác nhận được kết quả. Yêu cầu có thể đã được ghi nhận. Hãy kiểm tra danh sách trước khi quyết định gửi lại.');
    this.review.set('required');
    this.loadHistory(1);
  }

  private handleAccessError(error: HttpErrorResponse): boolean {
    if (error.status !== 401 && error.status !== 403) return false;
    this.endSession(error.status === 401
      ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
      : 'Bạn không có quyền sử dụng chức năng đổi ca.');
    return true;
  }

  private inSession<T>(request: Observable<T>): Observable<T> {
    return request.pipe(
      tap({ next: () => this.confirmSession(), error: () => this.confirmSession() }),
      takeUntil(this.sessionEnded),
      takeUntilDestroyed(this.destroyRef),
    );
  }

  private confirmSession(): boolean {
    if (this.accessError()) return false;
    if (this.sessionToken && this.sessionToken === localStorage.getItem('access_token') &&
      this.sessionUser === localStorage.getItem('user')) return true;

    this.endSession('Phiên đăng nhập đã thay đổi. Hãy mở lại trang Đổi ca.');
    return false;
  }

  private endSession(message: string): void {
    this.accessError.set(message);
    this.form.reset();
    this.schedule.set(null);
    this.history.set(null);
    this.scheduleError.set('');
    this.historyError.set('');
    this.actionError.set('');
    this.review.set(null);
    this.success.set(false);
    this.sessionEnded.next();
  }
}

function validateReason(control: AbstractControl<string>): ValidationErrors | null {
  const length = control.value.trim().length;
  if (length === 0) return { required: true };
  return length > reasonLimit ? { maxlength: true } : null;
}

function isCreatedRequest(item: ShiftChangeRequest | null, sent: CreateShiftChangeRequest): boolean {
  return !!item && isNonEmptyGuid(item.id) &&
    item.originalShiftAssignmentId === sent.shiftAssignmentId &&
    (item.shiftAssignmentId === null || item.shiftAssignmentId === sent.shiftAssignmentId) &&
    item.status === 'Pending' && item.reason === sent.reason &&
    typeof item.shiftName === 'string' && !!item.shiftName.trim() && formatWorkDate(item.workDate) !== '—' &&
    isUtcTimestamp(item.scheduledStartUtc) && isUtcTimestamp(item.scheduledEndUtc) &&
    Date.parse(item.scheduledEndUtc) > Date.parse(item.scheduledStartUtc) &&
    isUtcTimestamp(item.createdAt) && (item.updatedAt === null || isUtcTimestamp(item.updatedAt));
}

function isUtcTimestamp(value: unknown): value is string {
  return typeof value === 'string' && value.endsWith('Z') && Number.isFinite(Date.parse(value));
}
