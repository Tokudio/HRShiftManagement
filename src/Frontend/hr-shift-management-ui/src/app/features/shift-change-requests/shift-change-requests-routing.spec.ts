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

describe('Điều hướng Employee Workspace giữa Nghỉ phép và Đổi ca', () => {
  const shift = '/employee/shift-change-requests';
  const leave = '/employee/leave-requests';
  const shiftHistory = environment.apiBaseUrl + '/shift-change-requests/me?page=1&pageSize=20';
  const leaveHistory = environment.apiBaseUrl + '/leave-requests/me?page=1&pageSize=20';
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
        { provide: NotificationService, useValue: { changes$: EMPTY, unreadCount: () => of({ count: 2 }), resetUnreadTotal: () => {} } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => { localStorage.clear(); http.verify(); });

  function login(role = 'Employee'): void {
    localStorage.setItem('access_token', 'token-a');
    localStorage.setItem('user', JSON.stringify({ id: 'a', fullName: 'Nhân viên A', role }));
  }

  it.each([[null, '/login'], ['Manager', '/shifts'], ['Admin', '/admin/users']])(
    'employeeGuard chặn truy cập trực tiếp tab Đổi ca với vai trò %s', async (role, expected) => {
      if (role) login(role);
      await RouterTestingHarness.create(shift);
      expect(TestBed.inject(Router).url).toBe(expected);
      http.expectNone(shiftHistory);
      http.expectNone(request => request.url.endsWith('/my-schedule'));
    },
  );

  it('mở route hiện có, nhấp chuyển hai chiều và giữ sidebar active trên cả hai trang', async () => {
    login();
    const h = await RouterTestingHarness.create(leave);
    const sidebar = () => h.routeNativeElement?.querySelector('nav[aria-label="Điều hướng nhân viên"] a[href="' + leave + '"]');
    const tab = (url: string) => h.routeNativeElement?.querySelector<HTMLAnchorElement>('app-request-tabs a[href="' + url + '"]');
    const flushLeave = () => http.expectOne(leaveHistory).flush({ items: [], page: 1, hasMore: false });

    flushLeave();
    h.detectChanges();
    expect(sidebar()?.classList.contains('active')).toBe(true);
    expect(tab(leave)?.getAttribute('aria-current')).toBe('page');
    tab(shift)?.click();
    await h.fixture.whenStable();
    const req = http.expectOne(shiftHistory);
    expect(req.request.headers.get('Authorization')).toBe('Bearer token-a');
    req.flush({ items: [], page: 1, hasMore: false });
    http.expectOne(request => request.url.endsWith('/my-schedule')).flush([]);
    h.detectChanges();
    expect(TestBed.inject(Router).url).toBe(shift);
    expect(sidebar()?.classList.contains('related-active')).toBe(true);
    expect(sidebar()?.getAttribute('aria-current')).toBe('page');
    expect(tab(shift)?.getAttribute('aria-current')).toBe('page');
    expect(Array.from(h.routeNativeElement?.querySelectorAll('h1') ?? []).map(h1 => h1.textContent)).toEqual(['Đổi ca']);

    tab(leave)?.click();
    await h.fixture.whenStable();
    flushLeave();
    h.detectChanges();
    expect(TestBed.inject(Router).url).toBe(leave);
    expect(sidebar()?.classList.contains('active')).toBe(true);
    expect(h.routeNativeElement?.textContent).toContain('Gửi yêu cầu nghỉ phép');
  });

  it('lịch cá nhân hiện có tiếp tục hiển thị tên và giờ khi API trả thêm shiftAssignmentId', async () => {
    login();
    const h = await RouterTestingHarness.create('/employee/schedule');
    const req = http.expectOne(request => request.url.endsWith('/my-schedule'));
    req.flush([{
      shiftAssignmentId: '10000000-0000-0000-0000-000000000001',
      workDate: req.request.params.get('from'), shiftName: 'Ca kiểm thử lịch', startTime: '09:00:00', endTime: '16:15:00',
    }]);
    h.detectChanges();
    const row = h.routeNativeElement?.querySelector('tbody tr')?.textContent;
    expect(row).toContain('Ca kiểm thử lịch');
    expect(row).toContain('09:00');
    expect(row).toContain('16:15');
    expect(Array.from(h.routeNativeElement?.querySelectorAll('h1') ?? []).map(h1 => h1.textContent)).toEqual(['Lịch làm việc']);
    expect(Array.from(h.routeNativeElement?.querySelectorAll('button') ?? []).filter(button => button.textContent?.trim() === 'Đăng xuất')).toHaveLength(1);
  });
});
