import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, ViewEncapsulation, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subscription, of, switchMap } from 'rxjs';
import { PayrollDialog } from '../payroll/payroll-dialog';
import { AchievementApi, AdminAward, Badge, EmployeeOption, Page, achievementError, imageUrl, localDay, points } from './achievement-api';
import { AchievementSession } from './achievement-session';

type Panel = 'edit' | 'remove' | 'award' | 'history';

@Component({
  selector: 'app-admin-badges',
  imports: [FormsModule, ReactiveFormsModule, PayrollDialog],
  providers: [AchievementSession],
  encapsulation: ViewEncapsulation.None,
  styleUrl: './achievement.scss',
  templateUrl: './admin-badges.html',
})
export class AdminBadges {
  private readonly api = inject(AchievementApi);
  private readonly destroy = inject(DestroyRef);
  readonly session = inject(AchievementSession);
  private listRequest?: Subscription;
  private panelRequest?: Subscription;
  private upload?: File;
  private localImage?: string;
  private pendingAward?: { badge: string; user: string };
  readonly image = imageUrl;
  readonly day = localDay;
  readonly points = points;
  readonly badges = signal<Page<Badge> | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly panel = signal<Panel | null>(null);
  readonly badge = signal<Badge | null>(null);
  readonly preview = signal<string | null>(null);
  readonly busy = signal(false);
  readonly panelLoading = signal(false);
  readonly panelError = signal('');
  readonly employees = signal<Page<EmployeeOption> | null>(null);
  readonly employee = signal<EmployeeOption | null>(null);
  readonly history = signal<Page<AdminAward> | null>(null);
  search = '';
  private searchedTerm = '';
  private page = 1;
  readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
    description: ['', [Validators.required, Validators.maxLength(1000)]],
    rewardPoints: [10, [Validators.required, Validators.min(1), Validators.max(2147483647), Validators.pattern(/^\d+$/)]],
    isActive: [true],
  });

  constructor() {
    this.destroy.onDestroy(() => this.clearImage());
    this.load();
  }

  load(page = this.page): void {
    if (!this.session.check()) return;
    this.listRequest?.unsubscribe();
    this.page = page;
    this.badges.set(null);
    this.loading.set(true);
    this.error.set('');
    this.listRequest = this.api.badges(page).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: result => {
        this.loading.set(false);
        if (!result.items.length && page > 1) this.load(page - 1);
        else this.badges.set(result);
      },
      error: err => { this.loading.set(false); this.error.set(achievementError(err)); },
    });
  }

  open(panel: Panel, badge?: Badge): void {
    if (this.busy() || !this.session.check()) return;
    this.close();
    this.badge.set(badge ?? null);
    this.panel.set(panel);
    switch (panel) {
      case 'edit':
        this.form.reset(badge ?? { name: '', description: '', rewardPoints: 10, isActive: true });
        this.preview.set(badge ? this.image(badge.imagePath) : null);
        break;
      case 'award':
        if (badge && this.pendingAward?.badge === badge.id) {
          this.panel.set('history');
          this.loadHistory();
          break;
        }
        this.search = '';
        this.searchEmployees(1, true);
        break;
      case 'history': this.loadHistory(); break;
    }
  }

  close(): void {
    if (this.busy()) return;
    this.panelRequest?.unsubscribe();
    this.panel.set(null);
    this.panelError.set('');
    this.panelLoading.set(false);
    this.employee.set(null);
    this.employees.set(null);
    this.history.set(null);
    this.clearImage();
  }

  chooseImage(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    this.panelError.set('');
    if (!['image/png', 'image/jpeg', 'image/webp'].includes(file.type) || file.size > 2 * 1024 * 1024 || !file.size) {
      this.panelError.set('Chọn ảnh JPG, PNG hoặc WebP tối đa 2 MiB.');
      input.value = '';
      return;
    }
    this.clearImage();
    this.upload = file;
    this.localImage = URL.createObjectURL(file);
    this.preview.set(this.localImage);
  }

  save(): void {
    if (this.busy() || !this.session.check()) return;
    this.form.markAllAsTouched();
    const input = this.form.getRawValue();
    const existing = this.badge();
    if (this.form.invalid || !input.name.trim() || !input.description.trim() || (!this.upload && !existing)) {
      this.panelError.set('Cần nhập tên, mô tả, điểm nguyên dương và chọn ảnh.');
      return;
    }
    this.panelError.set('');
    this.busy.set(true);
    const uploaded = this.upload ? this.api.upload(this.upload) : of({ imagePath: existing!.imagePath });
    uploaded.pipe(this.session.guard(), switchMap(({ imagePath }) => this.api.save({
      ...input, name: input.name.trim(), description: input.description.trim(), imagePath,
    }, existing?.id)), this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: () => this.finish(existing ? 'Đã cập nhật huy hiệu.' : 'Đã tạo huy hiệu.'),
      error: error => this.mutationError(error),
    });
  }

  remove(): void {
    const badge = this.badge();
    if (!badge || this.busy() || !this.session.check()) return;
    this.busy.set(true);
    this.api.remove(badge.id).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: result => this.finish(result.archived ? 'Đã ngừng hoạt động. Lịch sử và điểm đã trao được giữ lại.' : 'Đã xóa huy hiệu.'),
      error: error => this.mutationError(error),
    });
  }

  searchEmployees(page = 1, apply = false): void {
    if (this.busy() || !this.session.check()) return;
    if (apply) {
      this.searchedTerm = this.search.trim();
      this.employee.set(null);
    }
    this.panelRequest?.unsubscribe();
    this.panelLoading.set(true);
    this.panelError.set('');
    this.employees.set(null);
    this.panelRequest = this.api.employees(this.searchedTerm, page).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: result => { this.employees.set(result); this.panelLoading.set(false); },
      error: err => { this.panelError.set(achievementError(err)); this.panelLoading.set(false); },
    });
  }

  award(): void {
    const badge = this.badge(), employee = this.employee();
    if (!badge || !employee || this.busy() || this.pendingAward?.badge === badge.id || !this.session.check()) return;
    this.busy.set(true);
    this.panelError.set('');
    this.pendingAward = { badge: badge.id, user: employee.id };
    this.api.award(badge.id, employee.id).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: saved => {
        this.busy.set(false);
        if (saved?.badgeId !== badge.id || !saved?.id) {
          this.unknownAward();
          return;
        }
        this.pendingAward = undefined;
        this.notice.set(`Đã trao “${saved.name}” cho ${employee.fullName} (+${this.points(saved.awardedPoints)} điểm).`);
        this.panel.set('history');
        this.loadHistory();
        this.load();
      },
      error: error => {
        this.busy.set(false);
        if (!(error instanceof HttpErrorResponse) || error.status === 0 || error.status >= 500) {
          this.unknownAward();
        } else {
          this.pendingAward = undefined;
          this.panelError.set(achievementError(error, 'Không trao được huy hiệu. Hãy kiểm tra dữ liệu.'));
          if (error.error?.code === 'DuplicateAward') {
            this.notice.set('Nhân viên đã nhận huy hiệu này. Có thể đối chiếu trong lịch sử.');
            this.panel.set('history');
            this.loadHistory();
            this.load();
          }
        }
      },
    });
  }

  loadHistory(page = 1): void {
    const badge = this.badge();
    if (!badge || !this.session.check()) return;
    this.panelRequest?.unsubscribe();
    this.history.set(null);
    this.panelLoading.set(true);
    this.panelError.set('');
    this.panelRequest = this.api.awards(badge.id, page).pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: result => {
        this.history.set(result);
        this.panelLoading.set(false);
        const pending = this.pendingAward;
        if (pending?.badge === badge.id && result.items.some(item => item.userId === pending.user)) {
          this.pendingAward = undefined;
          this.notice.set('Đã xác minh lượt trao trong lịch sử.');
          this.load();
        }
      },
      error: error => { this.panelLoading.set(false); this.panelError.set(achievementError(error)); },
    });
  }

  get awaitingAward(): boolean {
    return !!this.pendingAward && this.pendingAward.badge === this.badge()?.id;
  }
  acknowledge(): void {
    if (!this.history() || !this.awaitingAward) return;
    this.pendingAward = undefined;
    this.notice.set('Đã xem lịch sử. Hãy tiếp tục đối chiếu nếu yêu cầu trước vẫn đang xử lý.');
  }

  private unknownAward(): void {
    this.notice.set('Chưa xác định kết quả trao. Hãy đối chiếu lịch sử trước khi thao tác tiếp.');
    this.panel.set('history');
    this.loadHistory();
  }

  private mutationError(error: unknown): void {
    this.busy.set(false);
    if (!(error instanceof HttpErrorResponse) || error.status === 0 || error.status >= 500) {
      this.close();
      this.notice.set('Chưa xác định kết quả lưu. Hãy kiểm tra lại danh sách trước khi gửi thao tác mới.');
      this.load();
    } else this.panelError.set(achievementError(error, 'Thao tác chưa được lưu. Hãy kiểm tra dữ liệu.'));
  }

  private finish(message: string): void {
    this.busy.set(false);
    this.close();
    this.notice.set(message);
    this.load();
  }

  private clearImage(): void {
    if (this.localImage) URL.revokeObjectURL(this.localImage);
    this.localImage = undefined;
    this.upload = undefined;
    this.preview.set(null);
  }
}
