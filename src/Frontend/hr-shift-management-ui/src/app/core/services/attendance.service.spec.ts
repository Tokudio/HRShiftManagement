import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { authInterceptor } from '../interceptors/auth.interceptor';
import { AttendanceService } from './attendance.service';

describe('AttendanceService', () => {
  const url = `${environment.apiBaseUrl}/attendance`;
  const shiftAssignmentId = '00000000-0000-0000-0000-000000000001';
  let api: AttendanceService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.setItem('access_token', 'attendance-test-token');
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    api = TestBed.inject(AttendanceService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('access_token');
    http.verify();
  });

  it('dùng API base URL, JWT interceptor và truyền tham số phân trang', () => {
    api.getCurrent().subscribe();
    const current = http.expectOne({ method: 'GET', url: `${url}/me` });
    expect(current.request.headers.get('Authorization')).toBe('Bearer attendance-test-token');
    current.flush({ eligibleShifts: [], openAttendance: null, lastCheckedOutAttendance: null });

    api.getHistory(3, 20).subscribe();
    http.expectOne({ method: 'GET', url: `${url}/me/history?page=3&pageSize=20` })
      .flush({ items: [], page: 3, hasMore: false });
  });

  it.each(['check-in', 'check-out'] as const)('%s chỉ gửi shiftAssignmentId', action => {
    const request = action === 'check-in' ? api.checkIn(shiftAssignmentId) : api.checkOut(shiftAssignmentId);
    request.subscribe();
    const post = http.expectOne({ method: 'POST', url: `${url}/${action}` });
    expect(post.request.body).toStrictEqual({ shiftAssignmentId });
    expect(post.request.headers.get('Authorization')).toBe('Bearer attendance-test-token');
    post.flush({});
  });
});
