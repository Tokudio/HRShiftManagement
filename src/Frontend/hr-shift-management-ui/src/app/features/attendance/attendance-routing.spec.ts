import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { EMPTY, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { routes } from '../../app.routes';
import { authInterceptor } from '../../core/interceptors/auth.interceptor';
import { NotificationService } from '../../core/services/notification.service';

@Component({ template: '' })
class RedirectDestination {}

describe('Route và tài khoản Attendance', () => {
  const url = '/employee/attendance';
  const api = `${environment.apiBaseUrl}/attendance`;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          routes.find(route => route.path === 'employee')!,
          { path: 'login', component: RedirectDestination },
          { path: 'shifts', component: RedirectDestination },
          { path: 'admin/users', component: RedirectDestination },
        ]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: NotificationService, useValue: { changes$: EMPTY, unreadCount: () => of({ count: 0 }), resetUnreadTotal: () => {} } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    for (const key of ['access_token', 'refresh_token', 'user']) localStorage.removeItem(key);
    http.verify();
  });

  function setSession(id: string, role: string): void {
    localStorage.setItem('access_token', `token-${id}`);
    localStorage.setItem('user', JSON.stringify({ id, role, fullName: id }));
  }

  it.each([
    [null, '/login'], ['Manager', '/shifts'], ['Admin', '/admin/users'],
  ])('áp dụng employeeGuard khi truy cập URL trực tiếp với vai trò %s', async (role, destination) => {
    if (role) setSession('forbidden', role);
    const router = TestBed.inject(Router);
    await RouterTestingHarness.create(url);
    expect(router.url).toBe(destination);
    http.expectNone(`${api}/me`);
  });

  it('dùng Workspace và tải dữ liệu riêng sau khi đăng xuất rồi đổi tài khoản', async () => {
    setSession('employee-a', 'Employee');
    const harness = await RouterTestingHarness.create(url);
    expect(harness.routeNativeElement?.querySelector(`a[href="${url}"].active`)?.textContent).toContain('Chấm công');
    const first = http.expectOne(`${api}/me`);
    expect(first.request.headers.get('Authorization')).toBe('Bearer token-employee-a');
    first.flush({
      openAttendance: null,
      lastCheckedOutAttendance: null,
      eligibleShifts: [{
        shiftAssignmentId: '00000000-0000-0000-0000-000000000001',
        workDate: '2027-01-15',
        shiftName: 'Ca riêng của A',
        scheduledStartUtc: '2027-01-15T01:00:00Z',
        scheduledEndUtc: '2027-01-15T09:00:00Z',
      }],
    });
    const oldHistory = http.expectOne(`${api}/me/history?page=1&pageSize=20`);
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Ca riêng của A');

    harness.routeNativeElement?.querySelector<HTMLButtonElement>('button[aria-label="Đăng xuất"]')?.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/login');
    expect(localStorage.getItem('access_token')).toBeNull();
    expect(oldHistory.cancelled).toBe(true);

    setSession('employee-b', 'Employee');
    await harness.navigateByUrl(url);
    const second = http.expectOne(`${api}/me`);
    expect(second.request.headers.get('Authorization')).toBe('Bearer token-employee-b');
    expect(harness.routeNativeElement?.textContent).not.toContain('Ca riêng của A');
    second.flush({ openAttendance: null, eligibleShifts: [], lastCheckedOutAttendance: null });
    http.expectOne(`${api}/me/history?page=1&pageSize=20`).flush({ items: [], page: 1, hasMore: false });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Bạn chưa có lịch sử chấm công.');
    expect(harness.routeNativeElement?.textContent).not.toContain('Ca riêng của A');
  });
});
