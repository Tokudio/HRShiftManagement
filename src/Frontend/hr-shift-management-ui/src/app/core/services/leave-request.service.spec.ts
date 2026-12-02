import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { authInterceptor } from '../interceptors/auth.interceptor';
import { LeaveRequestService } from './leave-request.service';

describe('LeaveRequestService', () => {
  const url = `${environment.apiBaseUrl}/leave-requests`;
  let service: LeaveRequestService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.setItem('access_token', 'test-employee');
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    service = TestBed.inject(LeaveRequestService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('access_token');
    http.verify();
  });

  it('POST chỉ gửi hai timestamp và reason, cùng JWT từ interceptor', () => {
    const payload = {
      startTime: '2027-01-15T01:00:00.000Z',
      endTime: '2027-01-15T09:00:00.000Z',
      reason: 'Việc cá nhân',
    };
    service.create({ ...payload, ...{ userId: 'other', status: 'Approved', approvedBy: 'manager' } }).subscribe();
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toStrictEqual(payload);
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-employee');
    request.flush({}, { status: 201, statusText: 'Created' });
  });

  it('GET danh sách cá nhân truyền đúng page và pageSize', () => {
    service.getMyRequests(3, 20).subscribe();
    const request = http.expectOne({ method: 'GET', url: `${url}/me?page=3&pageSize=20` });
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-employee');
    request.flush({ items: [], page: 3, hasMore: false });
  });
});
