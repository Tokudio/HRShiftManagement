import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { authInterceptor } from '../interceptors/auth.interceptor';
import { MyScheduleService } from './my-schedule.service';
import { ShiftChangeRequestService } from './shift-change-request.service';

describe('API đổi ca và lịch cá nhân', () => {
  const endpoint = `${environment.apiBaseUrl}/shift-change-requests`;
  let http: HttpTestingController;
  let service: ShiftChangeRequestService;

  beforeEach(() => {
    localStorage.setItem('access_token', 'jwt-test');
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(ShiftChangeRequestService);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  it('POST chỉ gửi shiftAssignmentId và reason, dùng interceptor JWT và giữ status', () => {
    const input = { shiftAssignmentId: 'id', reason: 'Lý do', status: 'Approved', userId: 'other' };
    let status: number | undefined;
    service.create(input).subscribe(result => status = result.status);
    const request = http.expectOne({ url: endpoint, method: 'POST' });
    expect(request.request.headers.get('Authorization')).toBe('Bearer jwt-test');
    expect(request.request.body).toEqual({ shiftAssignmentId: 'id', reason: 'Lý do' });
    request.flush({}, { status: 201, statusText: 'Created' });
    expect(status).toBe(201);
  });

  it('GET lịch sử dùng đúng endpoint và tham số mặc định hoặc truyền vào', () => {
    service.getMyRequests().subscribe();
    http.expectOne({ url: endpoint + '/me?page=1&pageSize=20', method: 'GET' })
      .flush({ items: [], page: 1, hasMore: false });
    service.getMyRequests(3, 10).subscribe();
    http.expectOne({ url: endpoint + '/me?page=3&pageSize=10', method: 'GET' })
      .flush({ items: [], page: 3, hasMore: false });
  });

  it('lịch cá nhân đọc mảng phân công, giữ nguyên mã và các trường hiện có', () => {
    const item = { shiftAssignmentId: 'id', workDate: '2026-12-07', shiftName: 'Ca tối', startTime: '22:00:00', endTime: '06:00:00' };
    const result = vi.fn();
    TestBed.inject(MyScheduleService).getMySchedule('2026-12-07', '2026-12-13').subscribe(result);
    http.expectOne({ url: environment.apiBaseUrl + '/my-schedule?from=2026-12-07&to=2026-12-13', method: 'GET' })
      .flush([item]);
    expect(result).toHaveBeenCalledWith([item]);
  });
});
