import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subscription, catchError, map, of, switchMap } from 'rxjs';
import { PayrollApi } from './payroll-api';
import { PayrollDialog } from './payroll-dialog';
import { PayrollEvidenceView } from './payroll-evidence';
import { duration, localTime, money, rangeLabel, readError, roundedHoursLabel } from './payroll-format';
import { DateRange, HistoryPage, PayrollDetail, PayrollItem } from './payroll.models';
import { PayrollSession } from './payroll-session';

@Component({
  selector: 'app-payroll-history',
  imports: [FormsModule, RouterLink],
  templateUrl: './payroll-history.html',
})
export class PayrollHistory {
  private readonly api = inject(PayrollApi);
  private readonly session = inject(PayrollSession);
  private readonly destroy = inject(DestroyRef);
  private request?: Subscription;
  private pageNumber = 1;
  private filters: Partial<DateRange> = {};
  readonly loading = signal(false);
  readonly error = signal('');
  readonly result = signal<HistoryPage | null>(null);
  readonly money = money;
  readonly duration = duration;
  readonly time = localTime;
  readonly range = rangeLabel;
  fromDate = '';
  toDate = '';

  constructor() { this.load(); }

  filter(): void {
    if (this.fromDate && this.toDate && this.fromDate > this.toDate) {
      this.request?.unsubscribe();
      this.loading.set(false);
      this.result.set(null);
      this.error.set('Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.');
      return;
    }
    this.filters = {
      fromDate: this.fromDate || undefined,
      toDate: this.toDate || undefined,
    };
    this.load(1);
  }

  load(page = this.pageNumber): void {
    if (!this.session.check()) return;
    this.request?.unsubscribe();
    this.pageNumber = page;
    this.result.set(null);
    this.error.set('');
    this.loading.set(true);
    this.request = this.api.history(page, this.filters).pipe(this.session.guard(), takeUntilDestroyed(this.destroy))
      .subscribe({
        next: result => { this.result.set(result); this.loading.set(false); },
        error: error => { this.error.set(readError(error)); this.loading.set(false); },
      });
  }
}

@Component({
  selector: 'app-confirmed-payroll',
  imports: [RouterLink, PayrollDialog, PayrollEvidenceView],
  templateUrl: './confirmed-payroll.html',
})
export class ConfirmedPayroll {
  private readonly api = inject(PayrollApi);
  private readonly session = inject(PayrollSession);
  private readonly destroy = inject(DestroyRef);
  private id = '';
  private request?: Subscription;
  readonly result = signal<PayrollDetail | null>(null);
  readonly detail = signal<PayrollItem | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly money = money;
  readonly duration = duration;
  readonly roundedLabel = roundedHoursLabel;
  readonly time = localTime;
  readonly range = rangeLabel;

  constructor() {
    inject(ActivatedRoute).paramMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(params => {
      this.id = params.get('id') ?? '';
      this.load();
    });
  }

  load(): void {
    if (!this.session.check()) return;
    this.request?.unsubscribe();
    this.result.set(null);
    this.detail.set(null);
    this.error.set('');
    this.loading.set(true);
    this.request = of(this.id).pipe(
      switchMap(id => this.api.detail(id).pipe(map(result => ({ result, error: '' })))),
      catchError((error: unknown) => of({ result: null, error: readError(error) })),
      this.session.guard(), takeUntilDestroyed(this.destroy),
    ).subscribe(({ result, error }) => {
      this.result.set(result);
      this.error.set(error);
      this.loading.set(false);
    });
  }
}
