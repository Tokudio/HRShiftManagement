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

describe('Route và cách ly tài khoản nghỉ phép', () => {
  const route = '/employee/leave-requests';
  const list = `${environment.apiBaseUrl}/leave-requests/me?page=1&pageSize=20`;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          routes.find(item => item.path === 'employee')!,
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
    localStorage.setItem('user', JSON.stringify({ id, fullName: id, role }));
  }

  it.each([[null, '/login'], ['Manager', '/shifts'], ['Admin', '/admin/users']])(
    'dùng employeeGuard khi mở route trực tiếp với vai trò %s', async (role, redirected) => {
      if (role) setSession('non-employee', role);
      await RouterTestingHarness.create(route);
      expect(TestBed.inject(Router).url).toBe(redirected);
      http.expectNone(list);
    },
  );

  it('tải route trong Workspace và xóa dữ liệu lẫn bản nháp khi đăng xuất rồi đổi tài khoản', async () => {
    setSession('a', 'Employee');
    const harness = await RouterTestingHarness.create(route);
    expect(harness.routeNativeElement?.querySelector(`a[href="${route}"].active`)?.textContent).toContain('Nghỉ phép & đổi ca');
    const first = http.expectOne(list);
    expect(first.request.headers.get('Authorization')).toBe('Bearer token-a');
    first.flush({
      items: [{
        id: 'leave-a', startTimeUtc: '2027-01-15T02:00:00Z', endTimeUtc: '2027-01-15T03:00:00Z',
        reason: 'Dữ liệu của A', status: 'Pending', createdAt: '2027-01-14T02:00:00Z', updatedAt: null,
      }],
      page: 1,
      hasMore: false,
    });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Dữ liệu của A');
    const textarea = harness.routeNativeElement!.querySelector('textarea')!;
    textarea.value = 'Bản nháp của A';
    textarea.dispatchEvent(new Event('input'));
    harness.routeNativeElement?.querySelector<HTMLButtonElement>('.leave-page .page-header button')?.click();
    const stale = http.expectOne(list);

    harness.routeNativeElement?.querySelector<HTMLButtonElement>('button[aria-label="Đăng xuất"]')?.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/login');
    expect(localStorage.getItem('access_token')).toBeNull();
    expect(stale.cancelled).toBe(true);

    setSession('b', 'Employee');
    await harness.navigateByUrl(route);
    const second = http.expectOne(list);
    expect(second.request.headers.get('Authorization')).toBe('Bearer token-b');
    second.flush({ items: [], page: 1, hasMore: false });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Bạn chưa có yêu cầu nghỉ phép.');
    expect(harness.routeNativeElement?.textContent).not.toContain('Dữ liệu của A');
    expect(harness.routeNativeElement?.querySelector('textarea')?.value).toBe('');
    expect(JSON.stringify(localStorage)).not.toContain('Bản nháp của A');
    expect(JSON.stringify(sessionStorage)).not.toContain('Bản nháp của A');
  });
});
