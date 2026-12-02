import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize, Observable, Subject, Subscription, takeUntil, tap } from 'rxjs';
import { LeaveRequestPage } from '../../core/models/leave-request.model';
import { LeaveRequestService } from '../../core/services/leave-request.service';
import { RequestTabs } from '../../shared/request-tabs/request-tabs';
import { WorkspaceIcon } from '../../shared/workspace-icon/workspace-icon';
import { formatLeaveTime, vietnamLocalToUtc } from './leave-request-time';

const reasonLimit = 1000;
type FormField = 'startTime' | 'endTime' | 'reason';

@Component({
  selector: 'app-leave-requests',
  imports: [ReactiveFormsModule, RouterLink, RequestTabs, WorkspaceIcon],
  templateUrl: './leave-requests.html',
  host: { '(window:storage)': 'onStorageChange($event)' },
})
export class LeaveRequests {
  private readonly api = inject(LeaveRequestService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly sessionToken = localStorage.getItem('access_token');
  private readonly sessionEnded = new Subject<void>();
  private historyRequest?: Subscription;
  private requestedPage = 1;

  readonly form = inject(FormBuilder).nonNullable.group({
    startTime: ['', Validators.required],
    endTime: ['', Validators.required],
    reason: ['', validateReason],
  }, { validators: validatePeriod });
  readonly reasonLimit = reasonLimit;
  readonly history = signal<LeaveRequestPage | null>(null);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly historyError = signal('');
  readonly actionError = signal('');
  readonly accessError = signal('');
  readonly success = signal(false);
  readonly review = signal<'required' | 'ready' | null>(null);
  readonly showTime = formatLeaveTime;

  constructor() {
    this.loadHistory(1);
  }

  get reasonLength(): number {
    return this.form.controls.reason.value.trim().length;
  }

  fieldError(field: FormField): string {
    const control = this.form.controls[field];
    if (!control.touched) return '';
    if (field === 'reason') {
      if (control.hasError('required')) return 'Vui lòng nhập lý do nghỉ phép.';
      if (control.hasError('maxlength')) return 'Lý do tối đa 1.000 ký tự sau khi bỏ khoảng trắng đầu và cuối.';
      return '';
    }
    if (field === 'startTime') {
      if (control.hasError('required')) return 'Vui lòng nhập thời gian bắt đầu.';
      if (this.form.hasError('invalidStart')) return 'Thời gian bắt đầu không hợp lệ.';
      if (this.form.hasError('pastStart')) return 'Thời gian bắt đầu không được ở trong quá khứ.';
    } else {
      if (control.hasError('required')) return 'Vui lòng nhập thời gian kết thúc.';
      if (this.form.hasError('invalidEnd')) return 'Thời gian kết thúc không hợp lệ.';
      if (this.form.hasError('endOrder')) return 'Thời gian kết thúc phải sau thời gian bắt đầu.';
    }
    return '';
  }

  submit(): void {
    if (this.saving() || this.review() || !this.confirmSession()) return;

    this.success.set(false);
    this.actionError.set('');
    this.form.markAllAsTouched();
    this.form.updateValueAndValidity();
    if (this.form.invalid) return;
    const values = this.form.getRawValue();
    const start = vietnamLocalToUtc(values.startTime);
    const end = vietnamLocalToUtc(values.endTime);
    if (!start || !end) return;

    this.saving.set(true);
    this.inSession(this.api.create({
      startTime: start.toISOString(),
      endTime: end.toISOString(),
      reason: values.reason.trim(),
    })).pipe(finalize(() => this.saving.set(false))).subscribe({
      next: response => {
        if (response.status !== 201 || !response.body) {
          this.reviewUnconfirmedResult();
          return;
        }
        this.success.set(true);
        this.form.reset();
        this.loadHistory(1);
      },
      error: (error: HttpErrorResponse) => {
        if (this.handleAccessError(error)) return;
        if (error.status === 0 || error.status >= 500) {
          this.reviewUnconfirmedResult(error.status);
          return;
        }
        if (error.status === 409) {
          this.actionError.set('Khoảng thời gian nghỉ phép bị trùng với một yêu cầu đang chờ duyệt hoặc đã được duyệt.');
          this.loadHistory(1);
          return;
        }
        this.actionError.set(error.status === 400
          ? 'Dữ liệu yêu cầu không hợp lệ. Vui lòng kiểm tra lại thời gian và lý do nghỉ.'
          : 'Chưa thể gửi yêu cầu nghỉ phép. Vui lòng kiểm tra lại và thử lại.');
      },
    });
  }

  changePage(page: number): void {
    if (!this.loading() && !this.saving() && page >= 1) this.loadHistory(page);
  }

  refresh(): void {
    this.changePage(this.review() === 'required' ? 1 : this.requestedPage);
  }

  confirmReview(): void {
    if (this.review() !== 'ready' || this.loading() || !this.confirmSession()) return;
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
    if (event.key === 'access_token' || event.key === null) this.confirmSession();
  }

  private loadHistory(page: number): void {
    if (!this.confirmSession()) return;
    this.historyRequest?.unsubscribe();
    this.requestedPage = page;
    this.loading.set(true);
    this.historyError.set('');
    this.historyRequest = this.inSession(this.api.getMyRequests(page, 20))
      .pipe(finalize(() => this.loading.set(false)))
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
            : 'Không tải được danh sách yêu cầu nghỉ phép.');
        },
      });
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
      : 'Bạn không có quyền sử dụng chức năng nghỉ phép.');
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
    if (this.sessionToken && this.sessionToken === localStorage.getItem('access_token')) return true;

    this.endSession('Phiên đăng nhập đã thay đổi. Hãy mở lại trang Nghỉ phép.');
    return false;
  }

  private endSession(message: string): void {
    this.accessError.set(message);
    this.form.reset();
    this.history.set(null);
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

function validatePeriod(control: AbstractControl): ValidationErrors | null {
  const startValue = control.get('startTime')?.value as string;
  const endValue = control.get('endTime')?.value as string;
  const start = vietnamLocalToUtc(startValue);
  const end = vietnamLocalToUtc(endValue);
  const errors: ValidationErrors = {};
  if (startValue && !start) errors['invalidStart'] = true;
  if (endValue && !end) errors['invalidEnd'] = true;
  if (start && start.getTime() < Date.now()) errors['pastStart'] = true;
  if (start && end && end.getTime() <= start.getTime()) errors['endOrder'] = true;
  return Object.keys(errors).length ? errors : null;
}
