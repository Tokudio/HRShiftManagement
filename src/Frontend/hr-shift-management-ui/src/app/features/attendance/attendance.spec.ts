import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { AttendanceRecord, CurrentAttendance, EligibleAttendanceShift } from '../../core/models/attendance.model';
import { formatWorkingMinutes } from './attendance-format';
import { Attendance } from './attendance';

describe('Chấm công của nhân viên', () => {
  const url = `${environment.apiBaseUrl}/attendance`;
  const dayShift: EligibleAttendanceShift = {
    shiftAssignmentId: '00000000-0000-0000-0000-000000000001',
    shiftName: 'Ca sáng',
    workDate: '2027-01-15',
    scheduledStartUtc: '2027-01-15T01:00:00+00:00',
    scheduledEndUtc: '2027-01-15T09:00:00+00:00',
  };
  const nightShift: EligibleAttendanceShift = {
    shiftAssignmentId: '00000000-0000-0000-0000-000000000002',
    shiftName: 'Ca đêm gốc',
    workDate: '2027-01-15',
    scheduledStartUtc: '2027-01-15T15:00:00+00:00',
    scheduledEndUtc: '2027-01-15T23:00:00+00:00',
  };
  const opened: AttendanceRecord = {
    ...nightShift,
    id: 'attendance-open',
    checkedInAtUtc: '2027-01-15T15:00:01+00:00',
    checkedOutAtUtc: null,
    actualWorkingMinutes: null,
    status: 'CheckedIn',
  };
  const closed: AttendanceRecord = {
    ...opened,
    checkedOutAtUtc: '2027-01-15T23:30:03+00:00',
    actualWorkingMinutes: 510,
    status: 'CheckedOut',
  };
  const empty: CurrentAttendance = { openAttendance: null, eligibleShifts: [], lastCheckedOutAttendance: null };
  let fixture: ComponentFixture<Attendance>;
  let page: HTMLElement;
  let http: HttpTestingController;

  beforeEach(async () => {
    localStorage.setItem('access_token', 'employee-a');
    await TestBed.configureTestingModule({
      imports: [Attendance],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Attendance);
    fixture.detectChanges();
    page = fixture.nativeElement;
  });

  afterEach(() => {
    vi.useRealTimers();
    localStorage.removeItem('access_token');
    http.verify();
  });

  function render(current: CurrentAttendance, items: AttendanceRecord[] = [], hasMore = false): void {
    http.expectOne(`${url}/me`).flush(current);
    http.expectOne(`${url}/me/history?page=1&pageSize=20`).flush({ items, page: 1, hasMore });
    fixture.detectChanges();
  }

  function action(kind: 'Check-in' | 'Check-out'): HTMLButtonElement {
    const button = Array.from(page.querySelectorAll<HTMLButtonElement>('.actions button'))
      .find(element => element.textContent?.includes(kind));
    if (!button) throw new Error(`Không tìm thấy nút ${kind}`);
    return button;
  }

  it('hiển thị giờ mở ở Việt Nam và tự hỏi lại eligibility khi đến mốc Backend trả về', () => {
    vi.useFakeTimers();
    render({
      ...empty,
      checkInNotice: 'Bạn có thể chấm công từ 23:45 ngày 14/01/2027.',
      serverTimeUtc: '2027-01-14T16:44:59Z',
      nextCheckInTransitionUtc: '2027-01-14T16:45:00Z',
    });
    expect(page.textContent).toContain('23:45 ngày 14/01/2027');
    expect(action('Check-in').disabled).toBe(true);

    vi.advanceTimersByTime(999);
    http.expectNone(`${url}/me`);
    vi.advanceTimersByTime(1);
    http.expectOne(`${url}/me`).flush({
      ...empty,
      eligibleShifts: [{
        ...dayShift,
        scheduledStartUtc: '2027-01-14T17:15:00Z',
        scheduledEndUtc: '2027-01-15T01:15:00Z',
      }],
    });
    fixture.detectChanges();
    expect(action('Check-in').disabled).toBe(false);
    expect(page.textContent).toContain('00:15 – 08:15');
    http.expectNone(request => request.url.endsWith('/me/history'));
  });

  it.each(['đổi phiên', 'rời trang'])('hủy timer khi %s', action => {
    vi.useFakeTimers();
    render({
      ...empty,
      serverTimeUtc: '2027-01-15T00:29:59Z',
      nextCheckInTransitionUtc: '2027-01-15T00:30:00Z',
    });
    if (action === 'đổi phiên') {
      localStorage.setItem('access_token', 'employee-b');
      window.dispatchEvent(new StorageEvent('storage', { key: 'access_token' }));
    } else {
      fixture.destroy();
    }
    vi.advanceTimersByTime(1000);
    http.expectNone(`${url}/me`);
  });

  it.each([
    ['2027-01-15T15:00:00Z', false, '22:00:00 · 15/01/2027', 'Đúng giờ'],
    ['2027-01-15T15:00:00.0000001Z', true, '22:00:00.0000001 · 15/01/2027', 'Đi muộn'],
  ])('dùng trạng thái Backend và hiển thị thời điểm %s đủ chính xác', (checkedInAtUtc, isLate, time, label) => {
    const record = { ...opened, checkedInAtUtc, isLate };
    render({ ...empty, openAttendance: record }, [record]);
    expect(page.querySelector('.summary')?.textContent).toContain(time);
    expect(page.querySelector('.summary')?.textContent).toContain(label);
    expect(page.querySelector('tbody')?.textContent).toContain(label);
  });

  it('hiển thị loading, trạng thái chưa Check-in và dữ liệu trống', () => {
    expect(page.textContent).toContain('Đang tải trạng thái chấm công');
    expect(page.textContent).toContain('Đang tải lịch sử chấm công');
    expect(action('Check-out').disabled).toBe(true);

    render(empty);

    expect(page.textContent).toContain('Chưa check-in');
    expect(page.textContent).toContain('Hiện không có ca nào đủ điều kiện Check-in.');
    expect(page.textContent).toContain('Bạn chưa có lịch sử chấm công.');
    expect(action('Check-in').disabled).toBe(true);
    expect(action('Check-out').disabled).toBe(true);
  });

  it('yêu cầu chọn đúng phân công khi có nhiều ca và chỉ cập nhật Check-in khi API xác nhận', () => {
    render({ ...empty, eligibleShifts: [dayShift, nightShift] });
    expect(action('Check-in').disabled).toBe(true);
    const select = page.querySelector<HTMLSelectElement>('select')!;
    expect(select.value).toBe('');
    select.value = nightShift.shiftAssignmentId;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(action('Check-in').disabled).toBe(false);
    expect(page.querySelector('.shift-name')?.textContent?.trim()).toBe(nightShift.shiftName);
    expect(page.textContent).toContain('22:00 – 06:00 (+1 ngày)');

    action('Check-in').click();
    fixture.componentInstance.checkIn();
    fixture.detectChanges();
    expect(action('Check-in').disabled).toBe(true);
    expect(action('Check-out').disabled).toBe(true);
    expect(page.textContent).toContain('Đang Check-in');
    expect(page.textContent).not.toContain('Check-in thành công.');
    const post = http.expectOne({ method: 'POST', url: `${url}/check-in` });
    expect(post.request.body).toStrictEqual({ shiftAssignmentId: nightShift.shiftAssignmentId });
    post.flush(opened, { status: 201, statusText: 'Created' });
    render({ ...empty, openAttendance: opened }, [opened]);

    expect(page.textContent).toContain('Check-in thành công.');
    expect(page.textContent).toContain('Đã check-in');
    expect(page.textContent).toContain('22:00:01 · 15/01/2027');
    expect(action('Check-in').disabled).toBe(true);
    expect(action('Check-out').disabled).toBe(false);
  });

  it('hiển thị lỗi Check-in an toàn và giữ trạng thái nếu dữ liệu không hợp lệ', () => {
    render({ ...empty, eligibleShifts: [dayShift] });
    action('Check-in').click();
    http.expectOne({ method: 'POST', url: `${url}/check-in` })
      .flush({ message: 'private server payload' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(page.textContent).toContain('Dữ liệu gửi đi không hợp lệ.');
    expect(page.textContent).not.toContain('private server payload');
    expect(page.textContent).toContain('Chưa check-in');
    expect(action('Check-in').disabled).toBe(false);
    expect(action('Check-out').disabled).toBe(true);
  });

  it('Check-out phiên ca đêm từ ngày trước bằng mã gốc dù phân công đã bị gỡ', () => {
    render({ ...empty, openAttendance: opened });
    expect(page.textContent).toContain('15/01/2027');
    expect(page.textContent).toContain('22:00 – 06:00 (+1 ngày)');
    expect(page.textContent).toContain('Đã check-in');
    expect(action('Check-out').disabled).toBe(false);

    action('Check-out').click();
    fixture.componentInstance.checkOut();
    fixture.detectChanges();
    expect(action('Check-out').disabled).toBe(true);
    expect(page.textContent).toContain('Đang Check-out');
    const post = http.expectOne({ method: 'POST', url: `${url}/check-out` });
    expect(post.request.body).toStrictEqual({ shiftAssignmentId: nightShift.shiftAssignmentId });
    post.flush(closed);
    render({ ...empty, lastCheckedOutAttendance: closed }, [closed]);

    expect(page.textContent).toContain('Check-out thành công.');
    expect(page.textContent).toContain('Đã check-out');
    expect(page.textContent).toContain('06:30:03 · 16/01/2027');
    expect(page.querySelector('.summary')?.textContent).toContain('8 giờ 30 phút');
    expect(action('Check-out').disabled).toBe(true);
  });

  it('tải lại khi Check-out trả 409 và cho phép Check-in ca khác sau khi đóng phiên', () => {
    render({ ...empty, openAttendance: opened });
    action('Check-out').click();
    http.expectOne({ method: 'POST', url: `${url}/check-out` })
      .flush({ message: 'private response' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(page.textContent).toContain('Trạng thái chấm công đã thay đổi');
    expect(action('Check-out').disabled).toBe(true);
    render({ ...empty, lastCheckedOutAttendance: closed, eligibleShifts: [dayShift] }, [closed]);

    expect(page.textContent).toContain('Đã check-out');
    expect(action('Check-out').disabled).toBe(true);
    expect(action('Check-in').disabled).toBe(false);
    expect(page.querySelector('.shift-name')?.textContent?.trim()).toBe(dayShift.shiftName);
    expect(page.querySelector('.summary')?.textContent).toContain(nightShift.shiftName);
    expect(page.querySelector('.summary')?.textContent).toContain('8 giờ 30 phút');
    http.expectNone({ method: 'POST' });
  });

  it('giữ nút bị khóa đến khi GET xác minh được trạng thái sau lỗi mạng', () => {
    render({ ...empty, openAttendance: opened });
    action('Check-out').click();
    http.expectOne({ method: 'POST', url: `${url}/check-out` }).error(new ProgressEvent('error'));
    fixture.detectChanges();
    expect(page.textContent).toContain('Mất kết nối');
    expect(action('Check-out').disabled).toBe(true);
    http.expectOne(`${url}/me`).error(new ProgressEvent('error'));
    http.expectOne(`${url}/me/history?page=1&pageSize=20`).flush({ items: [], page: 1, hasMore: false });
    fixture.detectChanges();
    expect(action('Check-out').disabled).toBe(true);
    http.expectNone({ method: 'POST' });

    page.querySelector<HTMLButtonElement>('.header-actions button')!.click();
    render({ ...empty, lastCheckedOutAttendance: closed }, [closed]);
    expect(page.textContent).toContain('Đã check-out');
    expect(action('Check-out').disabled).toBe(true);
    http.expectNone({ method: 'POST' });
  });

  it('hiển thị đúng lỗi tải và chỉ thử lại các request GET', () => {
    http.expectOne(`${url}/me`).flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne(`${url}/me/history?page=1&pageSize=20`)
      .flush({ details: 'SQL connection state' }, { status: 500, statusText: 'Internal Server Error' });
    fixture.detectChanges();
    expect(page.textContent).toContain('Phiên đăng nhập đã hết hạn.');
    expect(page.textContent).toContain('Máy chủ gặp lỗi.');
    expect(page.textContent).not.toContain('SQL connection state');

    const retry = Array.from(page.querySelectorAll<HTMLButtonElement>('button'))
      .find(button => button.textContent?.includes('Tải lại lịch sử'))!;
    retry.click();
    http.expectOne(`${url}/me/history?page=1&pageSize=20`)
      .flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(page.textContent).toContain('Bạn không có quyền');
    http.expectNone({ method: 'POST' });
  });

  it('hiển thị lịch sử theo thứ tự API, dùng snapshot và phân trang', () => {
    const prior = { ...closed, id: 'prior', workDate: '2027-01-14', shiftName: 'Ca cũ' };
    render({ ...empty, eligibleShifts: [{ ...nightShift, shiftName: 'Mẫu ca mới' }] }, [prior, opened], true);

    const rows = page.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('Ca cũ');
    expect(rows[0].textContent).toContain('Đã check-out');
    expect(rows[1].textContent).toContain('Ca đêm gốc');
    expect(rows[1].textContent).toContain('22:00 – 06:00 (+1 ngày)');
    expect(rows[1].textContent).toContain('Đã check-in');
    expect(rows[1].textContent).not.toContain('Mẫu ca mới');
    page.querySelector<HTMLButtonElement>('.pagination button:last-child')!.click();
    http.expectOne(`${url}/me/history?page=2&pageSize=20`).flush({ items: [closed], page: 2, hasMore: false });
    fixture.detectChanges();
    expect(page.querySelector('.pagination')?.textContent).toContain('Trang 2');
    expect(page.querySelector<HTMLButtonElement>('.pagination button:last-child')?.disabled).toBe(true);
    expect(page.querySelector('tbody')?.textContent).toContain('16/01/2027');
  });

  it('hủy request khi phiên thay đổi và xóa dữ liệu của tài khoản cũ', () => {
    render({ ...empty, openAttendance: opened }, [opened]);
    expect(page.textContent).toContain(nightShift.shiftName);
    action('Check-out').click();
    const post = http.expectOne({ method: 'POST', url: `${url}/check-out` });

    localStorage.setItem('access_token', 'employee-b');
    window.dispatchEvent(new StorageEvent('storage', { key: 'access_token' }));
    fixture.detectChanges();

    expect(post.cancelled).toBe(true);
    expect(page.textContent).not.toContain(nightShift.shiftName);
    expect(page.textContent).toContain('Phiên đăng nhập đã thay đổi.');
  });

  it('bỏ qua response cũ khi token đổi trước khi nhận được storage event', () => {
    const current = http.expectOne(`${url}/me`);
    const history = http.expectOne(`${url}/me/history?page=1&pageSize=20`);
    localStorage.setItem('access_token', 'employee-b');
    current.flush({ ...empty, openAttendance: opened });
    fixture.detectChanges();
    expect(history.cancelled).toBe(true);
    expect(page.textContent).not.toContain(nightShift.shiftName);
  });

  it('hủy cả hai request tải dữ liệu khi rời trang', () => {
    const current = http.expectOne(`${url}/me`);
    const history = http.expectOne(`${url}/me/history?page=1&pageSize=20`);
    fixture.destroy();
    expect(current.cancelled).toBe(true);
    expect(history.cancelled).toBe(true);
  });

  it.each([
    [0, '0 phút'], [45, '45 phút'], [60, '1 giờ'], [510, '8 giờ 30 phút'],
  ])('định dạng %i phút từ Backend', (minutes, expected) => {
    expect(formatWorkingMinutes(minutes)).toBe(expected);
    render(empty);
  });
});
