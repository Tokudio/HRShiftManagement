import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, map, merge, of, switchMap, timer } from 'rxjs';
import { NotificationService } from '../../core/services/notification.service';

@Component({
  selector: 'app-notification-bell',
  imports: [RouterLink],
  template: `
    <a routerLink="/employee/notifications"
       [attr.aria-label]="count() ? 'Thông báo, ' + count() + ' chưa đọc' : 'Thông báo'">
      <span aria-hidden="true">🔔</span>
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
      width: 38px;
      height: 38px;
      border-radius: 8px;
      background: #eef1ff;
      text-decoration: none;
    }

    a:hover, a:focus-visible { background: #dfe5ff; }

    .badge {
      position: absolute;
      top: -5px;
      right: -6px;
      min-width: 18px;
      padding: 2px 4px;
      border-radius: 10px;
      background: #4438b5;
      color: #fff;
      font-size: 10px;
      text-align: center;
    }
  `,
})
export class NotificationBell {
  private readonly notifications = inject(NotificationService);

  readonly count = toSignal(merge(timer(0, 60_000), this.notifications.changes$).pipe(
    switchMap(() => this.notifications.unreadCount().pipe(
      map(response => response.count),
      catchError(() => of(null)),
    )),
  ), { initialValue: null });
}
