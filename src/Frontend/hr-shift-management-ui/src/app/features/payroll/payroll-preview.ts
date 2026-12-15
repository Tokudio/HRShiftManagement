import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { PayrollApi } from './payroll-api';
import { PayrollDialog } from './payroll-dialog';
import { PayrollEvidenceView } from './payroll-evidence';
import {
  currentPeriod, duration, errorCode, lastPeriod, money, months, periodKey, periodLabel, readError,
  samePeriod, validHash, validPeriod, warningLabel, warningSeverity, workDate,
} from './payroll-format';
import { Money, PayrollSummary, Period, Preview, PreviewEmployee } from './payroll.models';
import { PayrollSession } from './payroll-session';

@Component({
  selector: 'app-payroll-preview',
  imports: [FormsModule, RouterLink, PayrollDialog, PayrollEvidenceView],
  templateUrl: './payroll-preview.html',
})
export class PayrollPreview {
  private readonly api = inject(PayrollApi);
  private readonly session = inject(PayrollSession);
  private readonly destroy = inject(DestroyRef);
  private previewRequest?: Subscription;
  readonly selection = signal(lastPeriod());
  readonly data = signal<Preview | null>(null);
  readonly official = signal<PayrollSummary | null>(null);
  readonly detail = signal<PreviewEmployee | null>(null);
  readonly dialog = signal(false);
  readonly loading = signal(false);
  readonly submitting = signal(false);
  readonly checking = signal(false);
  readonly uncertain = signal(false);
  readonly checkedAbsent = signal(false);
  private knownConfirmed = false;
  readonly message = signal('');
  readonly error = signal('');
  readonly latest = currentPeriod();
  readonly months = months;
  readonly money = money;
  readonly duration = duration;
  readonly periodLabel = periodLabel;
  readonly label = warningLabel;
  readonly severity = warningSeverity;
  readonly date = workDate;
  readonly canLoad = computed(() => validPeriod(this.selection()) && periodKey(this.selection()) <= periodKey(this.latest));
  readonly canConfirm = computed(() => {
    const preview = this.data();
    return !!preview && samePeriod(preview, this.selection()) && validHash(preview.previewHash) &&
      preview.calculationVersion === 2 && preview.canConfirm === true && !preview.hasBlockingWarnings && !preview.confirmedPayrollId &&
      !this.official() && !this.loading() && !this.submitting() && !this.uncertain() && this.session.valid();
  });
  readonly flagged = computed(() => this.data()?.employees.filter(employee => employee.warnings.length > 0) ?? []);

  constructor() {
    if (this.session.unresolvedPayroll.has(periodKey(this.selection()))) this.markUncertain(this.selection());
  }

  select(field: keyof Period, value: number): void {
    if (this.submitting() || this.uncertain()) return;
    this.previewRequest?.unsubscribe();
    this.selection.update(period => ({ ...period, [field]: Number(value) }));
    this.data.set(null);
    this.official.set(null);
    this.detail.set(null);
    this.dialog.set(false);
    this.loading.set(false);
    this.error.set('');
    this.message.set('');
    if (this.session.unresolvedPayroll.has(periodKey(this.selection()))) this.markUncertain(this.selection());
  }

  load(): void {
    if (!this.canLoad() || this.submitting() || this.uncertain() || !this.session.check()) return;
    const period = this.selection();
    this.previewRequest?.unsubscribe();
    this.loading.set(true);
    this.data.set(null);
    this.dialog.set(false);
    this.detail.set(null);
    this.error.set('');
    this.previewRequest = this.api.preview(period).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: preview => {
        this.loading.set(false);
        if (samePeriod(preview, period)) this.data.set(preview);
        else this.error.set('Phản hồi không khớp kỳ lương đã chọn.');
      },
      error: error => {
        this.loading.set(false);
        this.error.set(readError(error));
      },
    });
  }

  submit(): void {
    const preview = this.data();
    if (!preview || !this.dialog() || !this.canConfirm() || !this.session.check()) return;
    const period = this.selection();
    const key = periodKey(period);
    this.session.unresolvedPayroll.add(key);
    this.submitting.set(true);
    this.error.set('');
    this.api.confirm({ ...period, previewHash: preview.previewHash })
      .pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
        next: result => {
          this.finishSubmit();
          if (!this.isOfficial(result, period)) {
            this.markUncertain(period);
            return;
          }
          this.acceptOfficial(result);
        },
        error: error => {
          this.finishSubmit();
          const code = errorCode(error);
          if (code === 'PayrollAlreadyConfirmed') {
            this.knownConfirmed = true;
            this.markUncertain(period, 'Kỳ đã được xác nhận. Đang tra cứu bảng lương chính thức.');
          } else if (error instanceof HttpErrorResponse && [400, 401, 403, 409].includes(error.status)) {
            this.session.unresolvedPayroll.delete(key);
            this.data.set(null);
            if (error.status === 409) {
              this.message.set(code === 'PayrollPreviewChanged'
                ? 'Dữ liệu đã thay đổi. Hãy xem lại bản tạm tính mới trước khi xác nhận.'
                : 'Kỳ chưa đủ điều kiện xác nhận. Hãy xem các cảnh báo mới.');
              this.load();
            } else {
              this.error.set(error.status === 400 ? 'Yêu cầu xác nhận không hợp lệ. Hãy tải lại bản tạm tính.' : readError(error));
            }
          } else {
            this.markUncertain(period);
          }
        },
      });
  }

  reconcile(): void {
    if (this.checking() || !this.uncertain() || !this.session.check()) return;
    const period = this.selection();
    this.checking.set(true);
    this.checkedAbsent.set(false);
    this.api.history(1, period).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: page => {
        this.checking.set(false);
        const result = Array.isArray(page?.items) ? page.items.find(row => this.isOfficial(row, period)) : undefined;
        if (result) this.acceptOfficial(result);
        else if (!this.knownConfirmed && Array.isArray(page?.items)) {
          this.checkedAbsent.set(true);
          this.message.set('Chưa tìm thấy bảng lương đã lưu. Yêu cầu trước vẫn có thể hoàn tất. Hãy kiểm tra lịch sử rồi tải lại bản tạm tính nếu cần xác nhận lại.');
        } else this.message.set('Chưa đọc được bảng lương chính thức của kỳ này. Hãy tra cứu lại lịch sử.');
      },
      error: () => {
        this.checking.set(false);
        this.message.set('Chưa tra cứu được kết quả. Hãy kiểm tra lại lịch sử trước khi thao tác tiếp.');
      },
    });
  }

  reviewAgain(): void {
    if (!this.checkedAbsent() || this.checking()) return;
    this.session.unresolvedPayroll.delete(periodKey(this.selection()));
    this.uncertain.set(false);
    this.checkedAbsent.set(false);
    this.message.set('Kiểm tra lại dữ liệu và mở hộp thoại mới nếu cần xác nhận.');
    this.load();
  }

  amount(row: PreviewEmployee): Money | null {
    return row.totalWorkingMinutes > 0 && !row.effectiveRate ? null : row.estimatedGrossSalary;
  }

  shiftFor(employee: PreviewEmployee, id: string | null): string | undefined {
    if (!id) return undefined;
    return employee.attendanceDetails.find(row => row.attendanceId === id || row.originalShiftAssignmentId === id)?.shiftName;
  }

  private finishSubmit(): void {
    this.submitting.set(false);
    this.dialog.set(false);
  }
  private markUncertain(period: Period, note = 'Chưa xác định được kết quả xác nhận. Đang tra cứu kỳ lương.') {
    this.session.unresolvedPayroll.add(periodKey(period));
    this.data.set(null);
    this.uncertain.set(true);
    this.message.set(note);
    this.reconcile();
  }
  private acceptOfficial(result: PayrollSummary): void {
    this.session.unresolvedPayroll.delete(periodKey(result));
    this.data.set(null);
    this.official.set(result);
    this.uncertain.set(false);
    this.message.set('Bảng lương đã được xác nhận và lưu chính thức.');
  }
  private isOfficial(result: PayrollSummary | null, period: Period): result is PayrollSummary {
    return !!result && samePeriod(result, period) && result.status === 'Confirmed' &&
      typeof result.payrollId === 'string' && /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(result.payrollId) &&
      typeof result.confirmedAtUtc === 'string' && Number.isFinite(Date.parse(result.confirmedAtUtc)) &&
      Number.isInteger(result.totalEmployees) && result.totalEmployees > 0 &&
      Number.isSafeInteger(result.totalWorkingMinutes) && result.totalWorkingMinutes >= 0 &&
      result.currency === 'VND' && /^\d+(?:\.0+)?$/.test(String(result.totalAmount));
  }
}
