import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { ShiftChangeRequest } from '../../core/models/shift-change-request.model';
import { ShiftChangeRequests } from './shift-change-requests';

const endpoint = environment.apiBaseUrl + '/shift-change-requests';
const scheduleUrl = environment.apiBaseUrl + '/my-schedule';
const monday = '2030-01-07';
const first = '01000000-0000-0000-0000-000000000001';
const second = '01000000-0000-0000-0000-000000000002';
const createdId = '02000000-0000-0000-0000-000000000001';
const assignment = {
  shiftAssignmentId: first, workDate: monday, shiftName: 'Ca tối',
  startTime: '22:00:00', endTime: '06:00:00',
};
const item: ShiftChangeRequest = {
  id: createdId, originalShiftAssignmentId: first, shiftAssignmentId: first, shiftName: 'Ca tối',
  workDate: monday, scheduledStartUtc: '2030-01-07T15:00:00Z', scheduledEndUtc: '2030-01-07T23:00:00Z',
  reason: 'Việc cá nhân', status: 'Pending', createdAt: '2030-01-06T18:40:00Z', updatedAt: null,
};

describe('Trang yêu cầu đổi ca', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<ShiftChangeRequests>;
  let component: ShiftChangeRequests;
  let now: ReturnType<typeof vi.spyOn>;
  const dom = () => fixture.nativeElement as HTMLElement;
  const getSchedule = (from = monday, to = '2030-01-13') =>
    http.expectOne({ method: 'GET', url: scheduleUrl + '?from=' + from + '&to=' + to });
  const getHistory = (page = 1) =>
    http.expectOne({ method: 'GET', url: endpoint + '/me?page=' + page + '&pageSize=20' });
  const post = () => http.expectOne({ method: 'POST', url: endpoint });
  const none = () => http.expectNone({ method: 'POST', url: endpoint });
  const flushHistory = (request: TestRequest, items: ShiftChangeRequest[] = [], page = 1, hasMore = false) =>
    request.flush({ items, page, hasMore });
  const fail = (request: TestRequest, status: number, message = 'Chi tiết nội bộ') =>
    request.flush({ message }, { status, statusText: 'Test error' });
  const initialize = (rows = [assignment], history: ShiftChangeRequest[] = []) => {
    getSchedule().flush(rows);
    flushHistory(getHistory(), history);
    fixture.detectChanges();
  };
  const fill = (reason = 'Việc cá nhân', shiftAssignmentId = first) =>
    component.form.setValue({ shiftAssignmentId, reason });

  beforeEach(() => {
    localStorage.setItem('access_token', 'employee-a');
    localStorage.setItem('user', JSON.stringify({ id: 'a', role: 'Employee' }));
    now = vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2030-01-06T18:30:00Z'));
    TestBed.configureTestingModule({
      imports: [ShiftChangeRequests],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ShiftChangeRequests);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    fixture.destroy();
    localStorage.clear();
    sessionStorage.clear();
    vi.restoreAllMocks();
  });

  it('tải tuần Việt Nam và lịch sử riêng, phân biệt đang tải với hai trạng thái rỗng', () => {
    expect(dom().textContent).toContain('Đang tải lịch làm việc');
    expect(dom().textContent).toContain('Đang tải danh sách yêu cầu');
    initialize([]);
    expect(dom().textContent).toContain('Bạn chưa có ca làm việc được phân công trong tuần này.');
    expect(dom().textContent).toContain('Bạn chưa có yêu cầu đổi ca.');
    expect(dom().querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBe(true);
  });

  it('chuyển tuần hủy GET cũ, giữ Reason và chỉ chọn ID phân công trong tuần mới', () => {
    const previous = getSchedule();
    flushHistory(getHistory());
    fill('Bản nháp');
    component.moveWeek(1);
    expect(previous.cancelled).toBe(true);
    expect(component.form.getRawValue()).toEqual({ reason: 'Bản nháp', shiftAssignmentId: '' });
    expect(component.week()).toEqual({ from: '2030-01-14', to: '2030-01-20' });
    getSchedule('2030-01-14', '2030-01-20').flush([{ ...assignment, shiftAssignmentId: second, workDate: '2030-01-15' }]);
    fill('Bản nháp');
    component.submit();
    expect(component.assignmentError).toContain('tuần đang xem');
    none();
    component.chooseWeek('2030-01-09');
    getSchedule().flush([assignment]);
    expect(component.form.controls.reason.value).toBe('Bản nháp');
  });

  it('tải lại lịch khi lỗi và báo lỗi dữ liệu nếu lịch cũ thiếu mã phân công', () => {
    fail(getSchedule(), 500);
    flushHistory(getHistory());
    fixture.detectChanges();
    expect(dom().textContent).toContain('Không tải được lịch làm việc');
    expect(dom().textContent).not.toContain('Bạn chưa có ca làm việc');
    component.reloadSchedule();
    getSchedule().flush([{ ...assignment, shiftAssignmentId: undefined }]);
    expect(component.scheduleError()).toContain('chưa khả dụng');
    component.reloadSchedule();
    getSchedule().flush([assignment]);
    expect(component.schedule()?.[0].shiftAssignmentId).toBe(first);
  });

  it('không gộp hai phân công cùng tên và hiển thị hai ngày của ca qua nửa đêm', () => {
    initialize([assignment, { ...assignment, shiftAssignmentId: second, workDate: '2030-01-08' }]);
    const select = dom().querySelector<HTMLSelectElement>('#shift-assignment')!;
    expect([...select.options].map(option => option.value)).toEqual(['', first, second]);
    select.value = second;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(component.selectedShift?.shiftAssignmentId).toBe(second);
    expect(select.selectedOptions[0]?.textContent).toContain('08/01/2030');
    expect(dom().querySelector('.selected-shift-window')?.textContent).toContain('22:00 · 08/01/2030');
    expect(dom().querySelector('.selected-shift-window')?.textContent).toContain('06:00 · 09/01/2030');
  });

  it('form chưa chọn ca và thiếu Reason báo lỗi từng trường, không gửi POST', () => {
    initialize();
    component.submit();
    fixture.detectChanges();
    expect(dom().querySelector('#shift-assignment-error')?.textContent).toContain('Vui lòng chọn ca');
    expect(dom().querySelector('#shift-reason-error')?.textContent).toContain('Vui lòng nhập lý do');
    none();
  });

  it.each(['', ' \t ', 'a'.repeat(1001)])('chặn Reason rỗng, trắng hoặc quá giới hạn', reason => {
    initialize();
    fill(reason);
    component.submit();
    expect(component.reasonError).toBeTruthy();
    none();
  });

  it('đếm và gửi đúng 1.000 ký tự sau trim', () => {
    initialize();
    fill('  ' + 'ệ'.repeat(1000) + '  ');
    expect(component.reasonLength).toBe(1000);
    component.submit();
    const request = post();
    expect(request.request.body).toEqual({ shiftAssignmentId: first, reason: 'ệ'.repeat(1000) });
    fail(request, 400);
  });

  it.each(['bad-guid', '00000000-0000-0000-0000-000000000000'])
    ('chặn ID phân công không hợp lệ', id => {
      initialize();
      fill('Lý do', id);
      component.submit();
      expect(component.assignmentError).toContain('tuần đang xem');
      none();
    });

  it.each(['2030-01-07T15:00:00Z', '2030-01-07T23:00:00Z'])
    ('kiểm tra lại thời điểm gửi với ca đã bắt đầu hoặc đã kết thúc', instant => {
      initialize();
      fill();
      now.mockReturnValue(Date.parse(instant));
      component.submit();
      fixture.detectChanges();
      expect(component.assignmentError).toContain('Ca đã bắt đầu hoặc đã kết thúc');
      expect(dom().querySelector<HTMLOptionElement>('option[value="' + first + '"]')?.disabled).toBe(true);
      none();
    });

  it('chỉ gửi một POST, xác nhận 201 rồi reset và tải lại trang đầu từ Backend', () => {
    initialize([], [item]);
    component.reloadSchedule();
    getSchedule().flush([assignment]);
    component.changePage(2);
    flushHistory(getHistory(2), [], 2);
    fill('  Việc cá nhân  ');
    component.submit();
    component.submit();
    const request = post();
    expect(request.request.body).toEqual({ shiftAssignmentId: first, reason: item.reason });
    fixture.detectChanges();
    expect(dom().querySelector<HTMLButtonElement>('button[type=submit]')?.disabled).toBe(true);
    request.flush(item, { status: 201, statusText: 'Created' });
    expect(component.form.getRawValue()).toEqual({ reason: '', shiftAssignmentId: '' });
    expect(component.history()?.items).toEqual([]);
    flushHistory(getHistory(), [item]);
    fixture.detectChanges();
    expect(dom().textContent).toContain('Đã gửi yêu cầu đổi ca');
    expect(dom().querySelector('.status')?.textContent?.trim()).toBe('Chờ duyệt');
    none();
  });

  it.each([200, 201])('response %s ngoài hợp đồng cần rà soát, không hiện thành công', status => {
    initialize();
    fill();
    component.submit();
    post().flush({ ...item, status: 'Approved' }, { status, statusText: 'Test' });
    expect(component.success()).toBe(false);
    expect(component.form.controls.reason.value).toBe(item.reason);
    expect(component.review()).toBe('required');
    flushHistory(getHistory());
    none();
  });

  it('lỗi 400 giữ bản nháp và dùng thông báo an toàn', () => {
    initialize();
    fill();
    component.submit();
    fail(post(), 400, '<b>Thông tin riêng tư</b>');
    expect(component.form.getRawValue()).toEqual({ reason: item.reason, shiftAssignmentId: first });
    expect(component.actionError()).toContain('không hợp lệ');
    expect(component.actionError()).not.toContain('Thông tin riêng tư');
  });

  it('404 tải lại lịch, yêu cầu chọn ca lại và giữ Reason', () => {
    initialize();
    fill();
    component.submit();
    fail(post(), 404);
    expect(component.actionError()).toContain('không còn khả dụng');
    getSchedule().flush([]);
    expect(component.form.getRawValue()).toEqual({ reason: item.reason, shiftAssignmentId: '' });
    none();
  });

  it.each(['Pending đã tồn tại', 'Ca đã bắt đầu', 'Phân công đã Check-in'])
    ('409 dùng thông báo eligibility chung và đồng bộ danh sách', detail => {
      initialize();
      fill();
      component.submit();
      fail(post(), 409, detail);
      expect(component.actionError()).toContain('không còn đủ điều kiện');
      expect(component.actionError()).not.toContain(detail);
      getSchedule().flush([assignment]);
      flushHistory(getHistory(), [item]);
      expect(component.form.getRawValue()).toEqual({ reason: item.reason, shiftAssignmentId: '' });
      none();
    });

  it.each([0, 500, 503])('lỗi %s giữ bản nháp và yêu cầu rà soát, không tự gửi POST lại', status => {
    initialize();
    fill();
    component.submit();
    const request = post();
    if (status === 0) request.error(new ProgressEvent('error'));
    else fail(request, status);
    const readBack = getHistory();
    expect(component.actionError()).toContain('có thể đã được ghi nhận');
    if (status === 503) expect(component.actionError()).toContain('Hệ thống đang bận');
    component.submit();
    component.confirmReview();
    expect(component.review()).toBe('required');
    fail(readBack, 500);
    fixture.detectChanges();
    expect(dom().textContent).toContain('Tải lại danh sách');
    component.retryHistory();
    flushHistory(getHistory(), status === 0 ? [item] : []);
    expect(component.review()).toBe('ready');
    component.submit();
    none();
    component.confirmReview();
    expect(component.review()).toBeNull();
    expect(component.form.controls.reason.value).toBe(item.reason);
    expect(component.success()).toBe(false);
    if (status === 0) expect(component.history()?.items).toEqual([item]);
  });

  it.each([401, 403])('lỗi %s xóa form, lịch và lịch sử của phiên cũ', status => {
    initialize([assignment], [item]);
    fill();
    component.submit();
    fail(post(), status);
    fixture.detectChanges();
    expect(component.accessError()).toBeTruthy();
    expect(component.schedule()).toBeNull();
    expect(component.history()).toBeNull();
    expect(component.form.getRawValue()).toEqual({ reason: '', shiftAssignmentId: '' });
    expect(dom().textContent).not.toContain(item.reason);
  });

  it('giữ thứ tự API, snapshot đã gỡ, trạng thái lạ và Reason dưới dạng text', () => {
    const long = '<img src=x onerror=alert(1)>' + 'ệ'.repeat(850);
    const rows = [
      { ...item, id: 'approved', status: 'Approved', shiftName: 'Tên ca gốc', reason: long, shiftAssignmentId: null },
      { ...item, id: 'rejected', status: 'Rejected' },
      { ...item, id: 'unknown', status: 'Other' },
      item,
    ];
    getSchedule().flush([{ ...assignment, shiftName: 'Tên mới' }]);
    flushHistory(getHistory(), rows, 1, true);
    fixture.detectChanges();
    expect([...dom().querySelectorAll('.status')].map(el => el.textContent!.trim())).toEqual(
      ['Đã duyệt', 'Từ chối', 'Không rõ', 'Chờ duyệt'],
    );
    const firstRow = dom().querySelector('tbody tr')!;
    expect(firstRow.textContent).toContain('Phân công đã được gỡ');
    expect(firstRow.textContent).toContain('Tên ca gốc');
    expect(firstRow.textContent).toContain('06:00 · 08/01/2030');
    expect(firstRow.querySelector('.reason-text')?.textContent).toContain(long);
    expect(firstRow.querySelector('img')).toBeNull();
    component.changePage(2);
    flushHistory(getHistory(2), [], 2);
    fixture.detectChanges();
    expect(dom().textContent).toContain('Trang này chưa có yêu cầu.');
  });

  it('khôi phục GET sau lỗi độc lập với trạng thái lịch trống', () => {
    getSchedule().flush([]);
    fail(getHistory(), 500);
    fixture.detectChanges();
    expect(dom().textContent).toContain('Không tải được danh sách yêu cầu đổi ca');
    expect(dom().textContent).not.toContain('Bạn chưa có yêu cầu đổi ca.');
    component.retryHistory();
    flushHistory(getHistory());
  });

  it('đổi tài khoản hủy POST và GET còn chờ, đồng thời xóa toàn bộ dữ liệu cũ', () => {
    initialize([assignment], [item]);
    component.changePage(2);
    const oldGet = getHistory(2);
    fill();
    component.submit();
    const oldPost = post();
    localStorage.setItem('access_token', 'employee-b');
    window.dispatchEvent(new StorageEvent('storage', { key: 'access_token' }));
    expect(oldPost.cancelled).toBe(true);
    expect(oldGet.cancelled).toBe(true);
    expect(component.schedule()).toBeNull();
    expect(component.history()).toBeNull();
    expect(component.form.getRawValue()).toEqual({ reason: '', shiftAssignmentId: '' });
  });

  it('bỏ qua cả response lịch và lịch sử của tài khoản cũ trước khi nhận storage event', () => {
    const oldSchedule = getSchedule();
    const oldHistory = getHistory();
    localStorage.setItem('access_token', 'employee-b');
    oldHistory.flush({ items: [item], page: 1, hasMore: false });
    expect(oldSchedule.cancelled).toBe(true);
    expect(component.history()).toBeNull();
    expect(component.schedule()).toBeNull();
    expect(component.accessError()).toContain('Phiên đăng nhập đã thay đổi');
  });

  it('không ghi Reason, body hoặc lỗi vào console, storage hay URL', () => {
    initialize();
    const log = vi.spyOn(console, 'log').mockImplementation(() => {});
    const error = vi.spyOn(console, 'error').mockImplementation(() => {});
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    const privateReason = 'Lý do chỉ nằm trong bản nháp';
    fill(privateReason);
    component.submit();
    const request = post();
    expect(request.request.urlWithParams).not.toContain(privateReason);
    fail(request, 500, privateReason);
    flushHistory(getHistory(), [{ ...item, reason: privateReason }]);
    expect(JSON.stringify(localStorage)).not.toContain(privateReason);
    expect(JSON.stringify(sessionStorage)).not.toContain(privateReason);
    expect(log).not.toHaveBeenCalled();
    expect(error).not.toHaveBeenCalled();
    expect(warn).not.toHaveBeenCalled();
  });
});
