import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Subject, Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface EmployeeNotification {
  id: string;
  title: string;
  message: string;
  type: 'ShiftAssigned' | 'ShiftUpdated';
  shiftName: string;
  workDate: string;
  startTime: string;
  endTime: string;
  isRead: boolean;
  createdAt: string;
  readAt: string | null;
}

export interface NotificationPage {
  items: EmployeeNotification[];
  page: number;
  hasMore: boolean;
}

@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/notifications`;
  private readonly changes = new Subject<void>();
  private readonly unreadCountValue = signal<number | null>(null);
  readonly changes$ = this.changes.asObservable();
  readonly unreadTotal = this.unreadCountValue.asReadonly();

  list(page: number): Observable<NotificationPage> {
    return this.http.get<NotificationPage>(this.url, { params: { page } });
  }

  unreadCount(): Observable<{ count: number }> {
    return this.http.get<{ count: number }>(`${this.url}/unread-count`).pipe(tap({
      next: value => this.unreadCountValue.set(value.count),
      error: () => this.unreadCountValue.set(null),
    }));
  }

  resetUnreadTotal(): void {
    this.unreadCountValue.set(null);
  }

  refreshUnreadTotal(): void {
    this.changes.next();
  }

  markRead(id: string): Observable<void> {
    return this.http.patch<void>(`${this.url}/${id}/read`, null)
      .pipe(tap(() => this.changes.next()));
  }

  markAllRead(): Observable<void> {
    return this.http.patch<void>(`${this.url}/read-all`, null)
      .pipe(tap(() => this.changes.next()));
  }
}
