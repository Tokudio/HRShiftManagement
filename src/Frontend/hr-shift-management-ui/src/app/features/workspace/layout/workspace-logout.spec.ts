import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { environment } from '../../../../environments/environment';
import { AdminLayout } from '../../Admin/layout/admin-layout';
import { WorkspaceLayout } from './workspace-layout';

@Component({ template: '<h1>Đăng nhập</h1>' })
class LoginView {}

describe('Header và đăng xuất Admin / Manager', () => {
  afterEach(() => localStorage.clear());

  it.each(['Admin', 'Manager'] as const)('%s chỉ đăng xuất qua một nút trong Header', async role => {
    const admin = role === 'Admin';
    const name = admin ? 'admin' : 'manager';
    const page = admin ? 'users' : 'shifts';
    localStorage.setItem('user', JSON.stringify({ id: 'viewer', fullName: role, role }));
    localStorage.setItem('access_token', 'access');
    localStorage.setItem('refresh_token', 'refresh');

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        provideRouter([
          { path: 'login', component: LoginView },
          {
            path: name, data: { workspace: 'manager' }, component: admin ? AdminLayout : WorkspaceLayout,
            children: [{
              path: page,
              loadComponent: admin
                ? () => import('../../Admin/user/users').then(m => m.Users)
                : () => import('../../shifts/shifts').then(m => m.Shifts),
            }],
          },
        ]),
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const h = await RouterTestingHarness.create(`/${name}/${page}`);
    http.expectOne(r => r.url === environment.apiBaseUrl + (admin ? '/Users' : '/shifts')).flush([]);
    h.detectChanges();

    const logout = Array.from(h.routeNativeElement!.querySelectorAll<HTMLButtonElement>('button'))
      .filter(button => button.textContent?.trim() === 'Đăng xuất');
    expect(logout).toHaveLength(1);
    expect(logout[0].closest('header')?.classList.contains('workspace-header')).toBe(true);
    logout[0].click();
    const revoke = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/Auth/revoke-token'));
    revoke.flush({});
    await h.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/login');
    expect(localStorage.getItem('user')).toBeNull();
    expect(localStorage.getItem('access_token')).toBeNull();
    expect(localStorage.getItem('refresh_token')).toBeNull();
    http.verify();
  });
});
