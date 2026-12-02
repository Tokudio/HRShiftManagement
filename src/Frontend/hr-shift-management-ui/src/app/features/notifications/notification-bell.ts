import { Component, DestroyRef, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, map, merge, of, switchMap, timer } from 'rxjs';
import { NotificationService } from '../../core/services/notification.service';
import { WorkspaceIcon } from '../../shared/workspace-icon/workspace-icon';

@Component({
  selector: 'app-notification-bell',
  imports: [RouterLink, WorkspaceIcon],
  template: `
    <a routerLink="/employee/notifications"
       [attr.aria-label]="count() ? 'Thông báo, ' + count() + ' chưa đọc' : 'Thông báo'">
      <app-workspace-icon name="bell" />
      @if (count(); as unread) {
        <span class="badge" aria-hidden="true">{{ unread > 99 ? '99+' : unread }}</span>
      }
    </a>
  `,
  styles: `
    a {
      position: relative;
      display: grid;
      place-items: center;
      width: var(--ew-control, 2.625rem);
      height: var(--ew-control, 2.625rem);
      border: 1px solid var(--ew-border, #e0e6ef);
      border-radius: var(--ew-control-radius, .5rem);
      background: var(--ew-surface, #fff);
      color: var(--ew-navy, #19274b);
      text-decoration: none;
    }

    a:hover, a:focus-visible { background: var(--ew-accent, #eef0ff); }

    .badge {
      position: absolute;
      top: -5px;
      right: -6px;
      min-width: 18px;
      padding: 2px 4px;
      border-radius: 10px;
      background: var(--ew-primary, #4f46e5);
      color: #fff;
      font-size: 10px;
      text-align: center;
    }
  `,
})
export class NotificationBell {
  private readonly notifications = inject(NotificationService);

  constructor() {
    // Reset khi rời workspace để không hiển thị số của phiên trước.
    inject(DestroyRef).onDestroy(() => this.notifications.resetUnreadTotal());
  }

  readonly count = toSignal(merge(timer(0, 60_000), this.notifications.changes$).pipe(
    switchMap(() => this.notifications.unreadCount().pipe(
      map(response => response.count),
      catchError(() => of(null)),
    )),
  ), { initialValue: null });
}
