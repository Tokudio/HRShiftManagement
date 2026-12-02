import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { EmployeeNotification } from '../../core/services/notification.service';
import { NotificationBell } from './notification-bell';
import { Notifications } from './notifications';

@Component({
  imports: [NotificationBell, Notifications],
  template: '<app-notification-bell /><app-notifications />',
})
class EmployeeNotificationsTestView {}

describe('Thông báo của nhân viên', () => {
  const apiUrl = `${environment.apiBaseUrl}/notifications`;
  const unread: EmployeeNotification = {
    id: 'notification-1',
    title: 'Bạn được phân công ca mới',
    message: 'Ca đêm ngày 15/01/2027, từ 22:00:00 đến 06:00:00 (ngày hôm sau).',
    type: 'ShiftAssigned',
    shiftName: 'Ca đêm',
    workDate: '2027-01-15',
    startTime: '22:00:00',
    endTime: '06:00:00',
    isRead: false,
    createdAt: '2027-01-14T20:00:00+00:00',
    readAt: null,
  };
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Notifications, EmployeeNotificationsTestView],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('hiển thị trạng thái tải rồi thông báo chưa có dữ liệu', () => {
    const fixture = TestBed.createComponent(Notifications);
    fixture.detectChanges();
    const view = fixture.nativeElement as HTMLElement;
    expect(view.textContent).toContain('Đang tải thông báo');

    http.expectOne(`${apiUrl}?page=1`).flush({ items: [], page: 1, hasMore: false });
    fixture.detectChanges();
    expect(view.textContent).toContain('Bạn chưa có thông báo.');
  });

  it('hiển thị lỗi khi tính năng chưa bật và cho phép tải lại', () => {
    const fixture = TestBed.createComponent(Notifications);
    fixture.detectChanges();
    const view = fixture.nativeElement as HTMLElement;

    http.expectOne(`${apiUrl}?page=1`).flush(null, { status: 503, statusText: 'Service Unavailable' });
    fixture.detectChanges();
    expect(view.querySelector('[role="alert"]')?.textContent).toContain('Thông báo chưa được kích hoạt.');

    view.querySelector('button')?.click();
    http.expectOne(`${apiUrl}?page=1`).flush({ items: [unread], page: 1, hasMore: true });
    fixture.detectChanges();
    expect(view.querySelector('.unread')?.textContent).toContain('15/01/2027');
    expect(view.querySelector('.unread')?.textContent).toContain('06:00:00 (ngày hôm sau)');
    view.querySelector<HTMLButtonElement>('.pagination button:last-child')?.click();
    http.expectOne(`${apiUrl}?page=2`).flush({ items: [unread], page: 2, hasMore: false });
    fixture.detectChanges();
    expect(view.querySelector('.pagination')?.textContent).toContain('Trang 2');
  });

  it('đánh dấu một mục hoặc tất cả và cập nhật số chưa đọc trên chuông', async () => {
    const fixture = TestBed.createComponent(EmployeeNotificationsTestView);
    fixture.detectChanges();
    const view = fixture.nativeElement as HTMLElement;

    http.expectOne(`${apiUrl}?page=1`).flush({
      items: [unread, { ...unread, id: 'notification-2' }], page: 1, hasMore: false,
    });
    await vi.waitFor(() => http.expectOne(`${apiUrl}/unread-count`).flush({ count: 2 }));
    fixture.detectChanges();
    expect(view.querySelector('.badge')?.textContent).toContain('2');
    expect(view.querySelector('.unread-total')?.textContent).toContain('2 chưa đọc');

    view.querySelector<HTMLButtonElement>('.notification button')?.click();
    fixture.detectChanges();
    expect(view.querySelector<HTMLButtonElement>('.notification button')?.disabled).toBe(true);
    http.expectOne({ method: 'PATCH', url: `${apiUrl}/notification-1/read` })
      .flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(`${apiUrl}/unread-count`).flush({ count: 1 });
    fixture.detectChanges();
    expect(view.querySelectorAll('.unread')).toHaveLength(1);
    expect(view.querySelector('.badge')?.textContent).toContain('1');
    expect(view.querySelector('.unread-total')?.textContent).toContain('1 chưa đọc');

    view.querySelector<HTMLButtonElement>('.toolbar button:last-child')?.click();
    http.expectOne({ method: 'PATCH', url: `${apiUrl}/read-all` })
      .flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(`${apiUrl}/unread-count`).flush({ count: 0 });
    fixture.detectChanges();
    expect(view.querySelectorAll('.unread')).toHaveLength(0);
    expect(view.querySelector('.badge')).toBeNull();
    expect(view.querySelector('.unread-total')?.textContent).toContain('0 chưa đọc');
  });

  it('giữ trạng thái chưa đọc nếu request đánh dấu thất bại', () => {
    const fixture = TestBed.createComponent(Notifications);
    fixture.detectChanges();
    const view = fixture.nativeElement as HTMLElement;

    http.expectOne(`${apiUrl}?page=1`).flush({ items: [unread], page: 1, hasMore: false });
    fixture.detectChanges();
    view.querySelector<HTMLButtonElement>('.notification button')?.click();
    http.expectOne({ method: 'PATCH', url: `${apiUrl}/notification-1/read` })
      .flush(null, { status: 500, statusText: 'Internal Server Error' });
    fixture.detectChanges();
    expect(view.querySelectorAll('.unread')).toHaveLength(1);
    expect(view.querySelector('[role="alert"]')?.textContent).toContain('Không đánh dấu được thông báo.');
  });
});
