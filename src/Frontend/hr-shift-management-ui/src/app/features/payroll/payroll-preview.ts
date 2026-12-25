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
  defaultPayrollRange, duration, errorCode, money, rangeKey, rangeLabel, readError, roundedHoursLabel,
  sameRange, todayVietnam, validHash, validRange, warningLabel, warningSeverity, workDate,
} from './payroll-format';
import { DateRange, Money, PayrollSummary, Preview, PreviewEmployee } from './payroll.models';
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
  readonly selection = signal<DateRange>(defaultPayrollRange());
  readonly today = todayVietnam();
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
  readonly money = money;
  readonly duration = duration;
  readonly roundedLabel = roundedHoursLabel;
  readonly rangeLabel = rangeLabel;
  readonly label = warningLabel;
  readonly severity = warningSeverity;
  readonly date = workDate;

  readonly canLoad = computed(() => {
    const r = this.selection();
    return validRange(r) && r.fromDate <= this.today;
  });

  readonly canConfirm = computed(() => {
    const preview = this.data();
    return !!preview && sameRange(preview, this.selection()) && validHash(preview.previewHash) &&
      preview.calculationVersion === 3 && preview.canConfirm === true && !preview.hasBlockingWarnings && !preview.confirmedPayrollId &&
      !this.official() && !this.loading() && !this.submitting() && !this.uncertain() && this.session.valid();
  });

  readonly flagged = computed(() => this.data()?.employees.filter(employee => employee.warnings.length > 0) ?? []);

  constructor() {
    if (this.session.unresolvedPayroll.has(rangeKey(this.selection()))) this.markUncertain(this.selection());
  }

  select(field: keyof DateRange, value: string): void {
    if (this.submitting() || this.uncertain()) return;
    this.previewRequest?.unsubscribe();
    this.selection.update(range => ({ ...range, [field]: value }));
    this.data.set(null);
    this.official.set(null);
    this.detail.set(null);
    this.dialog.set(false);
    this.loading.set(false);
    this.error.set('');
    this.message.set('');
    if (this.session.unresolvedPayroll.has(rangeKey(this.selection()))) this.markUncertain(this.selection());
  }

  load(): void {
    if (!this.canLoad() || this.submitting() || this.uncertain() || !this.session.check()) return;
    const range = this.selection();
    this.previewRequest?.unsubscribe();
    this.loading.set(true);
    this.data.set(null);
    this.dialog.set(false);
    this.detail.set(null);
    this.error.set('');
    this.previewRequest = this.api.preview(range).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: preview => {
        this.loading.set(false);
        if (sameRange(preview, range)) this.data.set(preview);
        else this.error.set('Phản hồi không khớp khoảng ngày tính lương đã chọn.');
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
    const range = this.selection();
    const key = rangeKey(range);
    this.session.unresolvedPayroll.add(key);
    this.submitting.set(true);
    this.error.set('');
    this.api.confirm({ ...range, previewHash: preview.previewHash })
      .pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
        next: result => {
          this.finishSubmit();
          if (!this.isOfficial(result)) {
            this.markUncertain(range);
            return;
          }
          this.acceptOfficial(result, key);
        },
        error: error => {
          this.finishSubmit();
          const code = errorCode(error);
          if (code === 'PayrollShiftAlreadyPaid' || code === 'PayrollAlreadyConfirmed') {
            this.session.unresolvedPayroll.delete(key);
            this.data.set(null);
            this.message.set('Một số ca làm việc đã được thanh toán ở bảng lương khác. Đang tải lại bản tạm tính mới.');
            this.load();
          } else if (error instanceof HttpErrorResponse && [400, 401, 403, 409].includes(error.status)) {
            this.session.unresolvedPayroll.delete(key);
            this.data.set(null);
            if (error.status === 409) {
              this.message.set(code === 'PayrollPreviewChanged'
                ? 'Dữ liệu đã thay đổi. Hãy xem lại bản tạm tính mới trước khi xác nhận.'
                : 'Kỳ chưa đủ điều kiện xác nhận. Hãy xem các cảnh báo mới.');
              this.load();
            } else {
              this.error.set(error.status === 400 ? readError(error) : readError(error));
            }
          } else {
            this.markUncertain(range);
          }
        },
      });
  }

  reconcile(): void {
    if (this.checking() || !this.uncertain() || !this.session.check()) return;
    const range = this.selection();
    this.checking.set(true);
    this.checkedAbsent.set(false);
    this.api.history(1, range).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: page => {
        this.checking.set(false);
        const result = Array.isArray(page?.items)
          ? page.items.find(row => this.isOfficial(row) && row.fromDate === range.fromDate)
          : undefined;
        if (result) this.acceptOfficial(result, rangeKey(range));
        else if (!this.knownConfirmed && Array.isArray(page?.items)) {
          this.checkedAbsent.set(true);
          this.message.set('Chưa tìm thấy bảng lương đã lưu. Hãy kiểm tra lịch sử rồi tải lại bản tạm tính nếu cần xác nhận lại.');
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
    this.session.unresolvedPayroll.delete(rangeKey(this.selection()));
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
  private markUncertain(range: DateRange, note = 'Chưa xác định được kết quả xác nhận. Đang tra cứu lịch sử.') {
    this.session.unresolvedPayroll.add(rangeKey(range));
    this.data.set(null);
    this.uncertain.set(true);
    this.message.set(note);
    this.reconcile();
  }
  private acceptOfficial(result: PayrollSummary, key: string): void {
    this.session.unresolvedPayroll.delete(key);
    this.data.set(null);
    this.official.set(result);
    this.uncertain.set(false);
    this.message.set('Bảng lương đã được xác nhận và lưu chính thức.');
  }
  private isOfficial(result: PayrollSummary | null): result is PayrollSummary {
    return !!result && result.status === 'Confirmed' &&
      typeof result.payrollId === 'string' && /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(result.payrollId) &&
      typeof result.confirmedAtUtc === 'string' && Number.isFinite(Date.parse(result.confirmedAtUtc)) &&
      Number.isInteger(result.totalEmployees) && result.totalEmployees > 0 &&
      Number.isSafeInteger(result.totalWorkingMinutes) && result.totalWorkingMinutes >= 0 &&
      result.currency === 'VND' && /^\d+(?:\.0+)?$/.test(String(result.totalAmount));
  }
}
