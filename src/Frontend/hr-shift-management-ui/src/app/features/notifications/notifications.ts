import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { NotificationPage, NotificationService } from '../../core/services/notification.service';

@Component({
  selector: 'app-notifications',
  imports: [DatePipe],
  templateUrl: './notifications.html',
  styleUrl: './notifications.scss',
})
export class Notifications {
  private readonly notifications = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);
  private requestedPage = 1;

  readonly result = signal<NotificationPage>({ items: [], page: 1, hasMore: false });
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly loadError = signal('');
  readonly actionError = signal('');

  constructor() {
    this.load(1);
  }

  load(page: number): void {
    this.requestedPage = page;
    this.loading.set(true);
    this.loadError.set('');
    this.actionError.set('');
    this.notifications.list(page).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: result => this.result.set(result),
      error: (error: HttpErrorResponse) => this.loadError.set(
        error.status === 503
          ? 'Thông báo chưa được kích hoạt.'
          : 'Không tải được danh sách thông báo.',
      ),
    });
  }

  retry(): void {
    this.load(this.requestedPage);
  }

  markRead(id?: string): void {
    if (this.saving()) return;

    this.saving.set(true);
    this.actionError.set('');
    const request = id ? this.notifications.markRead(id) : this.notifications.markAllRead();
    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.saving.set(false)),
    ).subscribe({
      next: () => this.result.update(result => ({
        ...result,
        items: result.items.map(item => !id || item.id === id ? { ...item, isRead: true } : item),
      })),
      error: () => this.actionError.set('Không đánh dấu được thông báo. Vui lòng thử lại.'),
    });
  }
}
