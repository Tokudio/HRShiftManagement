import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { LeaveRequest } from '../../core/models/leave-request.model';
import { LeaveRequests } from './leave-requests';

describe('Trang yêu cầu nghỉ phép', () => {
  const url = `${environment.apiBaseUrl}/leave-requests`;
  const start = '2027-01-15T23:45';
  const end = '2027-01-16T00:15';
  const valid = { startTime: start, endTime: end, reason: 'Việc cá nhân' };
  const pending: LeaveRequest = {
    id: 'leave-1',
    createdAt: '2027-01-14T20:00:00Z',
    startTimeUtc: '2027-01-15T16:45:00Z',
    endTimeUtc: '2027-01-15T17:15:00Z',
    reason: 'Việc cá nhân',
    status: 'Pending',
    updatedAt: null,
  };
  let fixture: ComponentFixture<LeaveRequests>;
  let component: LeaveRequests;
  let http: HttpTestingController;
  let view: HTMLElement;

  beforeEach(async () => {
    localStorage.setItem('access_token', 'employee-a');
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2027-01-15T01:00:00Z'));
    await TestBed.configureTestingModule({
      imports: [LeaveRequests],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LeaveRequests);
    component = fixture.componentInstance;
    view = fixture.nativeElement;
    fixture.detectChanges();
  });

  afterEach(() => {
    localStorage.removeItem('access_token');
    vi.restoreAllMocks();
    http.verify();
  });

  const get = (page = 1): TestRequest =>
    http.expectOne({ method: 'GET', url: `${url}/me?page=${page}&pageSize=20` });
  const post = (): TestRequest => http.expectOne({ method: 'POST', url });
  const sendButton = (): HTMLButtonElement => view.querySelector('button[type="submit"]')!;

  function render(items: LeaveRequest[] = [], page = 1, hasMore = false): void {
    get(page).flush({ items, page, hasMore });
    fixture.detectChanges();
  }

  function fill(data = valid): void {
    component.form.setValue(data);
    fixture.detectChanges();
  }

  it('hiển thị form, trạng thái tải và danh sách trống', () => {
    expect(view.querySelectorAll('input[required], textarea[required]')).toHaveLength(3);
    expect(view.textContent).toContain('Đang tải danh sách yêu cầu');
    render();
    expect(view.textContent).toContain('Bạn chưa có yêu cầu nghỉ phép.');
  });

  it('báo lỗi cho cả ba trường bắt buộc và không gửi request', () => {
    render();
    sendButton().click();
    fixture.detectChanges();
    expect(view.querySelector('#leave-start-error')?.textContent).toContain('Vui lòng nhập thời gian bắt đầu');
    expect(view.querySelector('#leave-end-error')?.textContent).toContain('Vui lòng nhập thời gian kết thúc');
    expect(view.querySelector('#leave-reason-error')?.textContent).toContain('Vui lòng nhập lý do');
    http.expectNone({ method: 'POST' });
  });

  it('từ chối lý do chỉ có khoảng trắng và giữ nguyên dữ liệu đã nhập', () => {
    render();
    fill({ ...valid, reason: ' \t\n ' });
    sendButton().click();
    fixture.detectChanges();
    expect(view.querySelector('#leave-reason-error')?.textContent).toContain('Vui lòng nhập lý do');
    expect(component.form.getRawValue()).toEqual({ ...valid, reason: ' \t\n ' });
    http.expectNone({ method: 'POST' });
  });

  it('đếm theo độ dài sau trim, chặn vượt giới hạn và chấp nhận đúng 1.000 ký tự', () => {
    render();
    const limit = 'a'.repeat(1000);
    fill({ ...valid, reason: ` ${limit}x ` });
    sendButton().click();
    fixture.detectChanges();
    expect(view.querySelector('#leave-reason-count')?.textContent).toContain('1001 / 1000');
    expect(view.querySelector('#leave-reason-error')?.textContent).toContain('tối đa 1.000');
    http.expectNone({ method: 'POST' });

    fill({ ...valid, reason: ` ${limit} ` });
    expect(view.querySelector('#leave-reason-count')?.textContent).toContain('1000 / 1000');
    sendButton().click();
    const request = post();
    expect(request.request.body.reason).toBe(limit);
    request.flush(null, { status: 400, statusText: 'Bad Request' });
  });

  it.each([
    [start, start, '#leave-end-error', 'phải sau thời gian bắt đầu'],
    [start, '2027-01-15T23:44', '#leave-end-error', 'phải sau thời gian bắt đầu'],
    ['2027-01-15T07:59', end, '#leave-start-error', 'không được ở trong quá khứ'],
    ['2027-02-30T09:00', end, '#leave-start-error', 'không hợp lệ'],
    [start, '2027-01-16T24:00', '#leave-end-error', 'không hợp lệ'],
  ])('từ chối khoảng nghỉ không hợp lệ %s đến %s', (startTime, endTime, selector, message) => {
    render();
    fill({ ...valid, startTime, endTime });
    sendButton().click();
    fixture.detectChanges();
    expect(view.querySelector(selector)?.textContent).toContain(message);
    expect(component.form.controls.reason.value).toBe(valid.reason);
    http.expectNone({ method: 'POST' });
  });

  it('gửi UTC và lý do đã trim, chặn gửi lặp và chỉ reset sau 201', () => {
    render([pending], 1, true);
    view.querySelector<HTMLButtonElement>('.pagination button:last-child')!.click();
    render([], 2);
    fill({ ...valid, reason: '  Việc cá nhân  ' });
    sendButton().click();
    component.submit();
    fixture.detectChanges();
    expect(sendButton().disabled).toBe(true);
    expect(view.querySelector('fieldset')?.disabled).toBe(true);
    expect(view.textContent).not.toContain('Đã gửi yêu cầu');
    const request = post();
    expect(request.request.body).toStrictEqual({
      startTime: '2027-01-15T16:45:00.000Z',
      endTime: '2027-01-15T17:15:00.000Z',
      reason: valid.reason,
    });
    request.flush(pending, { status: 201, statusText: 'Created' });
    render([pending]);

    expect(component.form.getRawValue()).toEqual({ startTime: '', endTime: '', reason: '' });
    expect(view.textContent).toContain('Đã gửi yêu cầu nghỉ phép.');
    expect(view.querySelector('.status')?.textContent).toContain('Chờ duyệt');
    expect(view.textContent).toContain('23:45 · 15/01/2027');
    expect(view.textContent).toContain('00:15 · 16/01/2027');
    http.expectNone({ method: 'POST' });
  });

  it('giữ form sau 400 và chỉ hiển thị thông báo an toàn', () => {
    render();
    fill();
    sendButton().click();
    post().flush({ detail: 'Dữ liệu API riêng tư' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(view.textContent).toContain('Dữ liệu yêu cầu không hợp lệ');
    expect(view.textContent).not.toContain('Dữ liệu API riêng tư');
    expect(component.form.getRawValue()).toEqual(valid);
    expect(sendButton().disabled).toBe(false);
  });

  it('giữ form và đồng bộ trang đầu sau 409, không tự gửi POST', () => {
    render();
    fill();
    sendButton().click();
    post().flush(null, { status: 409, statusText: 'Conflict' });
    render([pending]);
    expect(view.textContent).toContain('Khoảng thời gian nghỉ phép bị trùng');
    expect(component.form.getRawValue()).toEqual(valid);
    http.expectNone({ method: 'POST' });
  });

  it.each([
    [0, 'Mất kết nối'],
    [503, 'Hệ thống đang bận'],
    [500, 'Chưa xác nhận được kết quả'],
    [200, 'Chưa xác nhận được kết quả'],
  ])('yêu cầu xem lại danh sách sau kết quả chưa xác định %i', (status, message) => {
    render();
    fill();
    sendButton().click();
    const request = post();
    if (status === 0) request.error(new ProgressEvent('error'));
    else request.flush(pending, { status, statusText: 'Test response' });
    fixture.detectChanges();
    expect(view.textContent).toContain(message);
    expect(view.textContent).toContain('Yêu cầu có thể đã được ghi nhận');
    expect(view.textContent).not.toContain('Đã gửi yêu cầu');
    expect(sendButton().disabled).toBe(true);
    component.submit();
    http.expectNone({ method: 'POST' });

    // Trang đầu rỗng vẫn không xác nhận POST đã thất bại.
    render();
    expect(view.textContent).toContain('Yêu cầu có thể đã được ghi nhận');
    expect(sendButton().disabled).toBe(true);
    view.querySelector<HTMLButtonElement>('.form-actions button[type="button"]')!.click();
    fixture.detectChanges();
    expect(sendButton().disabled).toBe(false);
    expect(component.form.getRawValue()).toEqual(valid);
    http.expectNone({ method: 'POST' });
  });

  it('giữ khóa gửi nếu chưa tải được danh sách và cho phép retry GET', () => {
    render();
    fill();
    sendButton().click();
    post().error(new ProgressEvent('error'));
    get().error(new ProgressEvent('error'));
    fixture.detectChanges();
    expect(sendButton().disabled).toBe(true);
    expect(view.querySelector<HTMLButtonElement>('.form-actions button[type="button"]')?.disabled).toBe(true);
    view.querySelector<HTMLButtonElement>('.retry')!.click();
    render([pending]);
    expect(view.querySelector<HTMLButtonElement>('.form-actions button[type="button"]')?.disabled).toBe(false);
    http.expectNone({ method: 'POST' });
  });

  it('cho phép tải lại GET sau lỗi khi mở trang', () => {
    get().flush({ detail: 'SQL details' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(view.textContent).toContain('Không tải được danh sách yêu cầu nghỉ phép.');
    expect(view.textContent).not.toContain('SQL details');
    view.querySelector<HTMLButtonElement>('.retry')!.click();
    render();
    expect(view.textContent).toContain('Bạn chưa có yêu cầu nghỉ phép.');
  });

  it('giữ thứ tự API, phân trang, render an toàn lý do dài và trạng thái lạ', () => {
    const reason = '<img src="test">' + 'd'.repeat(900);
    const entries = [
      { ...pending, id: 'approved', status: 'Approved', reason },
      { ...pending, id: 'rejected', status: 'Rejected' },
      pending,
      { ...pending, id: 'future', status: 'Future' },
    ] as LeaveRequest[];
    render(entries, 1, true);
    const labels = Array.from(view.querySelectorAll('.status')).map(item => item.textContent?.trim());
    expect(labels).toEqual(['Đã duyệt', 'Từ chối', 'Chờ duyệt', 'Không rõ']);
    expect(view.querySelector('.reason-text')?.textContent).toBe(reason);
    expect(view.querySelector('.reason-text img')).toBeNull();

    view.querySelector<HTMLButtonElement>('.pagination button:last-child')!.click();
    render([pending], 2);
    expect(view.querySelector('.pagination')?.textContent).toContain('Trang 2');
    expect(view.querySelector<HTMLButtonElement>('.pagination button:last-child')?.disabled).toBe(true);
  });

  it.each([
    [401, 'Phiên đăng nhập đã hết hạn'],
    [403, 'Bạn không có quyền'],
  ])('xóa danh sách và bản nháp khi API từ chối truy cập %i', (status, message) => {
    render([pending]);
    fill();
    sendButton().click();
    post().flush(null, { status, statusText: 'Access denied' });
    fixture.detectChanges();
    expect(view.textContent).toContain(message);
    expect(view.querySelector('textarea')).toBeNull();
    expect(view.textContent).not.toContain(pending.reason);
    expect(component.form.controls.reason.value).toBe('');
  });

  it('hủy POST và xóa dữ liệu riêng khi đổi tài khoản trong tab khác', () => {
    render([pending]);
    fill({ ...valid, reason: 'Bản nháp của A' });
    sendButton().click();
    const oldPost = post();
    localStorage.setItem('access_token', 'employee-b');
    window.dispatchEvent(new StorageEvent('storage', { key: 'access_token' }));
    fixture.detectChanges();

    expect(oldPost.cancelled).toBe(true);
    expect(component.form.controls.reason.value).toBe('');
    expect(view.textContent).not.toContain(pending.reason);
    expect(view.textContent).toContain('Phiên đăng nhập đã thay đổi');
  });

  it('bỏ qua response cũ khi token đã đổi dù chưa nhận storage event', () => {
    const request = get();
    localStorage.setItem('access_token', 'employee-b');
    request.flush({ items: [pending], page: 1, hasMore: false });
    fixture.detectChanges();
    expect(view.textContent).not.toContain(pending.reason);
    expect(view.textContent).toContain('Phiên đăng nhập đã thay đổi');
  });

  it('hủy GET đang chạy khi rời trang', () => {
    const request = get();
    fixture.destroy();
    expect(request.cancelled).toBe(true);
  });

  it('không log reason, body hoặc lỗi HTTP thô ra console', () => {
    const spies = (['log', 'error', 'warn', 'info', 'debug'] as const).map(method =>
      vi.spyOn(console, method).mockImplementation(() => {}));
    render();
    fill({ ...valid, reason: 'Thông tin riêng tư' });
    sendButton().click();
    post().flush({ body: { ...valid, reason: 'Thông tin riêng tư' } }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    for (const spy of spies) expect(spy).not.toHaveBeenCalled();
  });
});
