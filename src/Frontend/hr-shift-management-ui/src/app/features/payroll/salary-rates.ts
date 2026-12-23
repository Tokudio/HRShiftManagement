import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subscription } from 'rxjs';
import { PayrollApi } from './payroll-api';
import { PayrollDialog } from './payroll-dialog';
import { currentPeriod, errorCode, localTime, money, months, periodKey, readError, validHourlyRate } from './payroll-format';
import { RateHistory, RatePage, RateRecord, SalaryEmployee } from './payroll.models';
import { PayrollSession } from './payroll-session';

@Component({
  selector: 'app-salary-rates',
  imports: [FormsModule, ReactiveFormsModule, PayrollDialog],
  templateUrl: './salary-rates.html',
})
export class SalaryRates {
  private readonly api = inject(PayrollApi);
  private readonly session = inject(PayrollSession);
  private readonly destroy = inject(DestroyRef);
  private listRequest?: Subscription;
  private historyRequest?: Subscription;
  readonly today = currentPeriod();
  readonly months = months;
  readonly money = money;
  readonly time = localTime;
  readonly page = signal<RatePage | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly panelError = signal('');
  readonly busy = signal(false);
  readonly dialog = signal<'form' | 'history' | null>(null);
  readonly history = signal<RateHistory | null>(null);
  readonly historyLoading = signal(false);
  readonly reviewedUnknown = signal(false);
  readonly selectedHistoryId = signal<string | null>(null);
  readonly editing = signal<RateRecord | null>(null);
  readonly rateForm = new FormGroup({
    userId: new FormControl('', { nonNullable: true, validators: Validators.required }),
    hourlyRate: new FormControl('', { nonNullable: true, validators: control =>
      validHourlyRate(String(control.value)) ? null : { hourlyRate: true } }),
    effectiveMonth: new FormControl(this.today.month, { nonNullable: true, validators: [
      Validators.required, Validators.min(1), Validators.max(12), Validators.pattern(/^\d+$/),
    ] }),
    effectiveYear: new FormControl(this.today.year, { nonNullable: true, validators: [
      Validators.required, Validators.min(2000), Validators.max(2100), Validators.pattern(/^\d+$/),
    ] }),
  });
  search = '';
  private submittedSearch = '';
  private pageNumber = 1;

  constructor() { this.load(); }

  applySearch(): void {
    this.submittedSearch = this.search.trim();
    this.load(1);
  }
  load(page = this.pageNumber): void {
    if (!this.session.check()) return;
    this.listRequest?.unsubscribe();
    this.pageNumber = page;
    this.loading.set(true);
    this.error.set('');
    this.page.set(null);
    this.listRequest = this.api.rates(this.submittedSearch, page).pipe(this.session.guard(), takeUntilDestroyed(this.destroy))
      .subscribe({
        next: response => { this.page.set(response); this.loading.set(false); },
        error: error => { this.error.set(readError(error)); this.loading.set(false); },
      });
  }

  openHistory(userId: string): void {
    if (!this.session.check() || this.busy()) return;
    this.selectedHistoryId.set(userId);
    this.reviewedUnknown.set(false);
    this.dialog.set('history');
    this.loadHistory();
  }
  loadHistory(): void {
    const userId = this.selectedHistoryId();
    if (!userId || !this.session.check()) return;
    this.historyRequest?.unsubscribe();
    this.history.set(null);
    this.historyLoading.set(true);
    this.panelError.set('');
    this.apiRateHistory(userId);
  }
  private apiRateHistory(userId: string): void {
    this.historyRequest = this.api.rateHistory(userId).pipe(this.session.guard(), takeUntilDestroyed(this.destroy))
      .subscribe({
        next: response => {
          this.historyLoading.set(false);
          this.history.set(response);
          this.reviewedUnknown.set(this.session.unresolvedRates.has(userId));
        },
        error: error => { this.panelError.set(readError(error)); this.historyLoading.set(false); },
      });
  }

  openForm(user?: SalaryEmployee): void {
    if (!this.session.check() || this.busy()) return;
    if (user && this.session.unresolvedRates.has(user.userId)) {
      this.openHistory(user.userId);
      return;
    }
    this.editing.set(null);
    this.panelError.set('');
    this.rateForm.reset({ userId: user?.userId ?? '', hourlyRate: '', effectiveMonth: this.today.month, effectiveYear: this.today.year });
    this.dialog.set('form');
  }

  edit(rate: RateRecord): void {
    if (rate.isUsedInConfirmedPayroll || this.session.unresolvedRates.has(rate.userId)) return;
    this.editing.set(rate);
    this.panelError.set('');
    this.rateForm.reset({ userId: rate.userId, hourlyRate: String(rate.hourlyRate),
      effectiveMonth: rate.effectiveMonth, effectiveYear: rate.effectiveYear });
    this.dialog.set('form');
  }

  dismiss(): void {
    if (this.busy()) return;
    this.historyRequest?.unsubscribe();
    this.dialog.set(null);
    this.history.set(null);
    this.editing.set(null);
  }

  pending(userId: string): boolean { return this.session.unresolvedRates.has(userId); }
  acknowledgeHistory(): void {
    const id = this.selectedHistoryId();
    if (id && this.reviewedUnknown() && this.history()?.userId === id) {
      this.session.unresolvedRates.delete(id);
      this.reviewedUnknown.set(false);
      this.message.set('Đã xem lịch sử đơn giá. Hãy đối chiếu kết quả cũ trước khi thiết lập mức mới.');
    }
  }

  save(): void {
    if (this.busy() || !this.session.check()) return;
    this.rateForm.markAllAsTouched();
    if (this.rateForm.invalid) return;
    const { userId, hourlyRate, effectiveMonth, effectiveYear } = this.rateForm.getRawValue();
    if (this.pending(userId)) {
      this.openHistory(userId);
      return;
    }
    const rate = Number(hourlyRate.replace(',', '.'));
    const changing = this.editing();
    this.panelError.set('');
    this.message.set('');
    this.busy.set(true);
    this.session.unresolvedRates.add(userId);
    const request = changing ? this.api.updateRate(changing.id, rate)
      : this.api.createRate({ userId, hourlyRate: rate, effectiveMonth, effectiveYear });
    request.pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: saved => {
        this.busy.set(false);
        if (!saved?.id || saved.userId !== userId || Number(saved.hourlyRate) !== rate ||
            saved.effectiveMonth !== effectiveMonth || saved.effectiveYear !== effectiveYear ||
            (changing && saved.id !== changing.id)) {
          this.unknownRate(userId);
          return;
        }
        this.session.unresolvedRates.delete(userId);
        this.dismiss();
        this.message.set(changing ? 'Đã cập nhật mức lương.' : 'Đã thiết lập mức lương.');
        this.load();
      },
      error: error => {
        this.busy.set(false);
        if (error instanceof HttpErrorResponse && [400, 401, 403, 404, 409].includes(error.status)) {
          this.session.unresolvedRates.delete(userId);
          const code = errorCode(error);
          this.panelError.set(code === 'SalaryRateAlreadyUsed'
            ? 'Mức lương đã dùng hoặc ảnh hưởng kỳ đã xác nhận. Hãy tạo mức lương với kỳ hiệu lực phù hợp.'
            : error.status === 409
              ? 'Kỳ hiệu lực đã có mức lương hoặc dữ liệu đã thay đổi. Hãy đối chiếu lịch sử mức lương.'
              : error.status === 400 ? 'Mức lương hoặc kỳ hiệu lực không hợp lệ.' : readError(error));
        } else this.unknownRate(userId);
      },
    });
  }

  rateState(rate: RateRecord, current: RateHistory): string {
    const key = (r: RateRecord) => periodKey({ year: r.effectiveYear, month: r.effectiveMonth });
    if (key(rate) > periodKey(this.today)) return 'Hiệu lực sau';
    return current.rates.find(item => key(item) <= periodKey(this.today))?.id === rate.id ? 'Đang áp dụng' : 'Lịch sử';
  }

  private unknownRate(id: string): void {
    this.message.set('Chưa xác định được kết quả lưu. Hãy kiểm tra lịch sử đơn giá trước khi gửi thao tác khác.');
    this.openHistory(id);
  }
}
