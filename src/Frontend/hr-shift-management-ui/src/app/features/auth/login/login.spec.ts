import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { vi } from 'vitest';

import { Login } from './login';

describe('Login', () => {
  let component: Login;
  let fixture: ComponentFixture<Login>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(Login);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    for (const key of ['access_token', 'refresh_token', 'user']) localStorage.removeItem(key);
    vi.restoreAllMocks();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('đăng nhập và điều hướng Employee mà không ghi thông tin cá nhân vào console', () => {
    const log = vi.spyOn(console, 'log').mockImplementation(() => {});
    const logError = vi.spyOn(console, 'error').mockImplementation(() => {});
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    component.email = ' employee@example.test ';
    component.password = 'test-password';
    component.onLogin();

    const request = TestBed.inject(HttpTestingController)
      .expectOne(req => req.method === 'POST' && req.url.endsWith('/Auth/login'));
    expect(request.request.body).toStrictEqual({ email: 'employee@example.test', password: 'test-password' });
    request.flush({
      accessToken: 'fake-access-token',
      refreshToken: 'fake-refresh-token',
      expiresAt: '2027-01-15T23:00:00Z',
      user: { id: 'employee-id', fullName: 'Employee Example', email: 'employee@example.test', role: ' Employee ' },
    });

    expect(navigate).toHaveBeenCalledWith(['/my-schedule']);
    expect(localStorage.getItem('access_token')).toBe('fake-access-token');
    expect(component.isLoading).toBe(false);
    expect(log).not.toHaveBeenCalled();
    expect(logError).not.toHaveBeenCalled();
  });

  it('giữ phản hồi đăng nhập thất bại mà không ghi HTTP error ra console', () => {
    const log = vi.spyOn(console, 'log').mockImplementation(() => {});
    const logError = vi.spyOn(console, 'error').mockImplementation(() => {});
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    component.email = 'employee@example.test';
    component.password = 'wrong-test-password';
    component.onLogin();
    TestBed.inject(HttpTestingController).expectOne(req => req.url.endsWith('/Auth/login')).flush(
      { message: 'Thông tin đăng nhập không đúng.', privateDetail: 'mock private response' },
      { status: 401, statusText: 'Unauthorized' },
    );

    expect(component.errorMessage).toBe('Thông tin đăng nhập không đúng.');
    expect(component.isLoading).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
    expect(log).not.toHaveBeenCalled();
    expect(logError).not.toHaveBeenCalled();
  });
});
