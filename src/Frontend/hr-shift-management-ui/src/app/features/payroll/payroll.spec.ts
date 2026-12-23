import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { routes } from '../../app.routes';
import { PayrollApi } from './payroll-api';
import { duration, lastPeriod, localTime, money, validHourlyRate } from './payroll-format';
import { ConfirmedPayroll, PayrollHistory } from './payroll-history';
import { PayrollPreview } from './payroll-preview';
import { PayrollDetail, PayrollSummary, Preview, RateRecord } from './payroll.models';
import { PayrollSession } from './payroll-session';
import { SalaryRates } from './salary-rates';

const hash = 'a'.repeat(64);
const id = '7ece481a-e3d8-41b2-9b18-ad55c721e12a';
const older = { year: 2026, month: 10 };
const employee = {
  userId: 'employee', employeeCode: 'NV001', fullName: 'Nguyễn An', department: 'Vận hành', accountStatus: 1,
  currentRateId: null, hourlyRate: null, effectiveYear: null, effectiveMonth: null, hasRate: false,
};
const rate: RateRecord = {
  id: 'rate', userId: 'employee', hourlyRate: 25000.25, effectiveYear: 2026, effectiveMonth: 10,
  createdAt: '2026-10-01T00:00:00', updatedAt: null, isUsedInConfirmedPayroll: false,
};
const approved: PayrollSummary = {
  ...older, payrollId: id, periodStart: '2026-10-01', periodEndExclusive: '2026-11-01', totalEmployees: 1,
  totalWorkingMinutes: 9650, totalAmount: 4020833, currency: 'VND', status: 'Confirmed',
  confirmedAtUtc: '2026-11-01T01:00:00Z', confirmedByUserId: 'manager', previewHash: hash,
  calculationVersion: 2, totalWorkingHours: 9650 / 60,
};
const record = {
  workDate: '2026-10-31', originalShiftAssignmentId: 'night', shiftId: 'shift', shiftName: 'Ca đêm',
  attendanceId: 'attendance', scheduledStartUtc: '2026-10-31T15:00:00Z', scheduledEndUtc: '2026-10-31T23:00:00Z',
  checkedInAtUtc: '2026-10-31T15:00:00Z', checkedOutAtUtc: '2026-10-31T23:00:00Z',
  recordedWorkingMinutes: 480, validWorkingMinutes: 480, appliedHourlyRate: 25000.25, estimatedAmount: 200002,
  leaveCoverage: 0, warnings: [],
};
const preview: Preview = {
  ...older, periodStart: '2026-10-01', periodEndExclusive: '2026-11-01', generatedAtUtc: '2026-11-01T00:00:00Z',
  totalEmployees: 1, totalValidWorkingMinutes: 9650, totalEstimatedGrossSalary: 4020833, hasBlockingWarnings: false,
  previewHash: hash, blockingCodes: [], canConfirm: true, confirmedPayrollId: null, calculationVersion: 2,
  employees: [{ employeeId: 'employee', employeeCode: 'NV001', employeeName: 'Nguyễn An', employeeStatus: 1,
    totalWorkingMinutes: 9650, totalWorkingHours: 9650 / 60, estimatedGrossSalary: 4020833,
    effectiveRate: rate, canConfirm: true, attendanceDetails: [record], approvedLeaves: [], warnings: [] }],
};
const snapshot: PayrollDetail = {
  payroll: approved, items: [{ userId: 'employee', employeeCodeSnapshot: 'NV-CŨ', fullNameSnapshot: 'Tên đã lưu',
    rate, totalWorkingMinutes: 480, totalWorkingHours: 8, totalSalary: 200002, attendanceCount: 1,
    evidence: { version: 1, warnings: [], approvedLeaves: [], attendanceDetails: [record] } }],
};

function session(role = 'Manager'): void {
  localStorage.setItem('access_token', 'fixture');
  localStorage.setItem('user', JSON.stringify({ id: role, role }));
}
function setup() {
  session();
  TestBed.configureTestingModule({ providers: [
    provideHttpClient(), provideHttpClientTesting(), provideRouter([]), PayrollSession,
    { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id })) } },
  ] });
  return TestBed.inject(HttpTestingController);
}
const endpoint = (url: string, suffix: string) => url.endsWith('/api/' + suffix);
const confirmedPage = (items: PayrollSummary[]) => ({ items, page: 1, pageSize: 20, hasMore: false });

afterEach(() => {
  TestBed.inject(HttpTestingController).verify();
  localStorage.clear();
});

describe('Payroll Preview và Confirm', () => {
  function open() {
    const http = setup();
    const fixture = TestBed.createComponent(PayrollPreview);
    const page = fixture.componentInstance;
    page.select('year', older.year);
    page.select('month', older.month);
    page.load();
    return { fixture, page, http, request: http.expectOne(r => endpoint(r.url, 'payroll/preview')) };
  }
  function confirm(page: PayrollPreview, http: HttpTestingController) {
    page.dialog.set(true);
    page.submit();
    return http.expectOne(r => endpoint(r.url, 'payroll/confirm') && r.method === 'POST');
  }

  it('hiển thị phút, tiền Backend và ca đêm với hai ngày riêng', () => {
    const { request, fixture, page } = open();
    request.flush(JSON.stringify(preview));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('160 giờ 50 phút');
    expect(fixture.nativeElement.textContent).toContain('4.020.833 ₫');
    page.detail.set(preview.employees[0]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('31/10/2026');
    expect(fixture.nativeElement.textContent).toContain('01/11/2026');
    expect(fixture.nativeElement.textContent).toContain('200.002 ₫');
  });

  it('phân biệt 0 đồng, chưa tính được và blocker với CanConfirm từ API', () => {
    const { request, fixture, page } = open();
    const row = preview.employees[0];
    request.flush(JSON.stringify({ ...preview, canConfirm: false,
      blockingCodes: ['PayrollPeriodNotClosed', 'UnfinishedShiftInPeriod'], employees: [
        { ...row, estimatedGrossSalary: 0, effectiveRate: null, canConfirm: false,
          warnings: [{ code: 'MissingCheckOut', message: 'Chưa ghi nhận giờ ra', severity: 1 }] },
        { ...row, employeeId: 'other', totalWorkingMinutes: 0, estimatedGrossSalary: 0, effectiveRate: null },
      ] }));
    fixture.detectChanges();
    expect(page.canConfirm()).toBe(false);
    expect(fixture.nativeElement.textContent).toContain('Chưa tính được');
    expect(fixture.nativeElement.textContent).toContain('0 ₫');
    expect(fixture.nativeElement.textContent).toContain('Chưa ghi nhận giờ ra');
    expect(fixture.nativeElement.textContent).toContain('Ca thuộc kỳ chưa kết thúc');
  });

  it('đổi kỳ hủy GET cũ, đóng dialog và xóa hash cũ', () => {
    const { request, http, page } = open();
    page.select('month', 9);
    expect(request.cancelled).toBe(true);
    page.load();
    http.expectOne(r => r.params.get('month') === '9').flush(JSON.stringify({ ...preview, month: 9 }));
    page.dialog.set(true);
    page.select('month', 8);
    expect(page.data()).toBeNull();
    expect(page.dialog()).toBe(false);
    expect(page.canConfirm()).toBe(false);
  });

  it('mở và hủy dialog không POST, Confirm một lần với đúng ba trường', () => {
    const { request, http, page, fixture } = open();
    request.flush(JSON.stringify(preview));
    fixture.detectChanges();
    expect(page.canConfirm()).toBe(true);
    const action = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find(button => button.textContent?.includes('Xác nhận bảng lương'))!;
    action.click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('dialog[open]')).not.toBeNull();
    const cancel = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('dialog button'))
      .find(button => button.textContent?.includes('Quay lại'))!;
    cancel.click();
    http.expectNone(r => r.method === 'POST');
    const posted = confirm(page, http);
    page.submit();
    http.expectNone(r => r.method === 'POST');
    expect(posted.request.body).toEqual({ ...older, previewHash: hash });
    posted.flush(JSON.stringify(approved));
    expect(page.official()?.payrollId).toBe(id);
    expect(page.canConfirm()).toBe(false);
  });

  it.each(['PayrollPreviewChanged', 'PayrollHasBlockingWarnings'])('làm mới Preview khi %s mà không tự xác nhận', code => {
    const { request, http, page } = open();
    request.flush(JSON.stringify(preview));
    confirm(page, http).flush(JSON.stringify({ code }), { status: 409, statusText: 'Conflict' });
    expect(page.canConfirm()).toBe(false);
    const refresh = http.expectOne(r => endpoint(r.url, 'payroll/preview'));
    refresh.flush(JSON.stringify({ ...preview, previewHash: 'b'.repeat(64), canConfirm: false }));
    expect(page.data()?.previewHash).toBe('b'.repeat(64));
    http.expectNone(r => r.method === 'POST');
  });

  it.each([500, 503, 409, 0, 201])('tra đúng kỳ trước khi kết luận kết quả %s', status => {
    const { request, http, page } = open();
    request.flush(JSON.stringify(preview));
    const posted = confirm(page, http);
    if (status === 0) posted.error(new ProgressEvent('error'));
    else posted.flush(JSON.stringify(status === 409 ? { code: 'PayrollAlreadyConfirmed' } : {}),
      { status, statusText: 'Fixture status' });
    expect(page.uncertain()).toBe(true);
    expect(page.canConfirm()).toBe(false);
    const lookup = http.expectOne(r => endpoint(r.url, 'payroll') && r.params.get('year') === '2026');
    expect(lookup.request.params.get('month')).toBe('10');
    lookup.flush(JSON.stringify(confirmedPage([approved])));
    expect(page.official()?.status).toBe('Confirmed');
    http.expectNone(r => r.method === 'POST');
  });

  it('lịch sử chưa thấy kỳ vẫn khóa Confirm cho đến khi người dùng yêu cầu xem lại Preview', () => {
    const { request, http, page } = open();
    request.flush(JSON.stringify(preview));
    confirm(page, http).error(new ProgressEvent('error'));
    http.expectOne(r => endpoint(r.url, 'payroll')).flush(JSON.stringify(confirmedPage([])));
    expect(page.uncertain()).toBe(true);
    expect(page.message()).toContain('vẫn có thể hoàn tất');
    expect(page.canConfirm()).toBe(false);
    page.reviewAgain();
    http.expectOne(r => endpoint(r.url, 'payroll/preview')).flush(JSON.stringify(preview));
    expect(page.canConfirm()).toBe(true);
    http.expectNone(r => r.method === 'POST');
  });

  it('logout giữa Confirm hủy request và chặn kết quả của phiên cũ', () => {
    const { request, http, page } = open();
    request.flush(JSON.stringify(preview));
    const mutation = confirm(page, http);
    window.dispatchEvent(new Event('workmate:session-change'));
    expect(mutation.cancelled).toBe(true);
    expect(page.official()).toBeNull();
    expect(page.canConfirm()).toBe(false);
  });
});

describe('Salary rate', () => {
  function open() {
    const http = setup();
    const fixture = TestBed.createComponent(SalaryRates);
    const page = fixture.componentInstance;
    const list = { items: [employee], totalCount: 21, page: 1, pageSize: 20, hasNextPage: true };
    http.expectOne(r => endpoint(r.url, 'salary-rates')).flush(JSON.stringify(list));
    return { http, page, fixture, list };
  }
  const openCreate = (page: SalaryRates) => {
    page.openForm(employee);
    page.rateForm.patchValue({ hourlyRate: '25000,25', effectiveYear: 2026, effectiveMonth: 10 });
  };
  const history = { userId: employee.userId, employeeCode: 'NV001', fullName: employee.fullName,
    department: employee.department, rates: [rate] };

  it('tải danh sách, tìm kiếm và phân trang bằng tham số Backend', () => {
    const { http, page, fixture, list } = open();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Chưa thiết lập');
    page.search = ' An ';
    page.applySearch();
    http.expectOne(r => r.params.get('search') === 'An' && r.params.get('page') === '1').flush(JSON.stringify(list));
    page.load(2);
    http.expectOne(r => r.params.get('page') === '2').flush(JSON.stringify({ ...list, page: 2 }));
    expect(page.page()?.page).toBe(2);
  });

  it.each([{ hourlyRate: '0' }, { hourlyRate: '-1' }, { hourlyRate: '1.005' },
    { hourlyRate: '100000000.01' }, { effectiveMonth: 13 }, { effectiveYear: 1999 }, { userId: '' }])(
    'chặn form không hợp lệ %o', changes => {
      const { http, page } = open();
      openCreate(page);
      page.rateForm.patchValue(changes);
      page.save();
      http.expectNone(r => r.method === 'POST');
    });

  it('gửi mức có hai số thập phân và làm mới danh sách sau tạo', () => {
    const { http, page, list } = open();
    openCreate(page);
    page.save();
    const posted = http.expectOne(r => r.method === 'POST');
    expect(posted.request.body).toEqual({ userId: 'employee', hourlyRate: 25000.25, effectiveYear: 2026, effectiveMonth: 10 });
    posted.flush(JSON.stringify(rate));
    http.expectOne(r => endpoint(r.url, 'salary-rates')).flush(JSON.stringify(list));
    expect(page.message()).toContain('Đã thiết lập');
  });

  it('hiển thị trùng kỳ và không tự gửi lại', () => {
    const { http, page } = open();
    openCreate(page);
    page.save();
    http.expectOne(r => r.method === 'POST').flush('{}', { status: 409, statusText: 'Conflict' });
    expect(page.panelError()).toContain('Kỳ hiệu lực đã có');
    http.expectNone(r => r.method === 'POST');
  });

  it.each([true, false])('lịch sử và cập nhật đúng contract, used = %s', used => {
    const { http, page, list } = open();
    page.openHistory(employee.userId);
    http.expectOne(r => endpoint(r.url, 'salary-rates/employee')).flush(JSON.stringify(history));
    page.edit(rate);
    page.rateForm.controls.hourlyRate.setValue('27000');
    page.save();
    const put = http.expectOne(r => r.method === 'PUT');
    expect(put.request.body).toEqual({ hourlyRate: 27000 });
    if (used) {
      put.flush('{"code":"SalaryRateAlreadyUsed"}', { status: 409, statusText: 'Conflict' });
      expect(page.panelError()).toContain('Mức lương đã dùng');
    } else {
      put.flush(JSON.stringify({ ...rate, hourlyRate: 27000 }));
      http.expectOne(r => endpoint(r.url, 'salary-rates')).flush(JSON.stringify(list));
      expect(page.message()).toContain('Đã cập nhật');
    }
  });

  it('mất kết nối khi lưu chỉ tra cứu lịch sử và giữ trạng thái chưa xác định', () => {
    const { http, page } = open();
    openCreate(page);
    page.save();
    http.expectOne(r => r.method === 'POST').error(new ProgressEvent('error'));
    http.expectOne(r => endpoint(r.url, 'salary-rates/employee')).flush(JSON.stringify(history));
    expect(page.pending(employee.userId)).toBe(true);
    expect(page.reviewedUnknown()).toBe(true);
    http.expectNone(r => r.method === 'POST');
  });

  it('hiện trạng thái đã dùng và khóa sửa theo dữ liệu Backend', () => {
    const { http, fixture, page } = open();
    page.openHistory(employee.userId);
    http.expectOne(r => endpoint(r.url, 'salary-rates/employee')).flush(JSON.stringify({
      ...history, rates: [{ ...rate, isUsedInConfirmedPayroll: true }],
    }));
    fixture.detectChanges();
    const dialog = (fixture.nativeElement as HTMLElement).querySelector('dialog')!;
    expect(dialog.textContent).toContain('Đã dùng trong bảng lương');
    const edit = Array.from(dialog.querySelectorAll<HTMLButtonElement>('button'))
      .find(button => button.textContent?.trim() === 'Chỉnh sửa')!;
    expect(edit.disabled).toBe(true);
    http.expectNone(r => r.method === 'PUT');
  });
});

describe('History, snapshot và định dạng', () => {
  it('hiển thị lịch sử đúng kỳ, trạng thái rỗng và lỗi tải', () => {
    const http = setup();
    const fixture = TestBed.createComponent(PayrollHistory);
    http.expectOne(r => endpoint(r.url, 'payroll')).flush(JSON.stringify({ ...confirmedPage([approved]), hasMore: true }));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Đã xác nhận');
    fixture.componentInstance.load(2);
    http.expectOne(r => r.params.get('page') === '2').flush(JSON.stringify(confirmedPage([])));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Không có bảng lương');
    fixture.componentInstance.year = 2026;
    fixture.componentInstance.month = 10;
    fixture.componentInstance.filter();
    http.expectOne(r => r.params.get('month') === '10').flush('{}', { status: 500, statusText: 'Error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Không tải được');
  });

  it('dùng snapshot khi mở và tải lại chi tiết, không gọi Preview', () => {
    const http = setup();
    const fixture = TestBed.createComponent(ConfirmedPayroll);
    for (let index = 0; index < 2; index++) {
      http.expectOne(r => endpoint(r.url, 'payroll/' + id)).flush(JSON.stringify(snapshot));
      fixture.detectChanges();
      expect(fixture.nativeElement.textContent).toContain('Tên đã lưu');
      expect(fixture.nativeElement.textContent).toContain('NV-CŨ');
      expect(fixture.nativeElement.textContent).not.toMatch(/Chỉnh sửa|Xóa bảng lương/);
      if (index === 0) fixture.componentInstance.load();
    }
    http.expectNone(r => endpoint(r.url, 'payroll/preview'));
  });

  it('giữ chính xác decimal lớn từ JSON, null và 0, giờ Việt Nam', () => {
    const http = setup();
    let displayed = '';
    TestBed.inject(PayrollApi).history().subscribe(page => displayed = money(page.items[0].totalAmount));
    http.expectOne(r => endpoint(r.url, 'payroll')).flush('{"items":[{"totalAmount":999999999999999999}]}');
    expect(displayed).toBe('999.999.999.999.999.999 ₫');
    expect(money(0)).toBe('0 ₫');
    expect(money(null)).toBe('Chưa tính được');
    expect(duration(9650)).toBe('160 giờ 50 phút');
    expect(localTime('2026-10-31T23:00:00Z')).toContain('01/11/2026');
    expect(lastPeriod(new Date('2026-12-31T17:01:00Z'))).toEqual({ year: 2026, month: 12 });
    expect(validHourlyRate('99999999,99')).toBe(true);
  });
});

describe('Payroll Manager navigation', () => {
  it.each(['Admin', 'Employee', 'Manager'])('kiểm soát truy cập route trực tiếp cho %s', async role => {
    session(role);
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    const harness = await RouterTestingHarness.create('/manager/payroll/preview');
    const url = TestBed.inject(Router).url;
    if (role === 'Manager') {
      expect(url).toBe('/manager/payroll/preview');
      expect(harness.routeNativeElement?.textContent).toContain('Quản lý tiền lương');
    } else {
      expect(url).toBe(role === 'Admin' ? '/admin/dashboard' : '/employee/schedule');
      expect(harness.routeNativeElement?.textContent).not.toContain('Quản lý tiền lương');
      const http = TestBed.inject(HttpTestingController);
      for (const req of http.match(r => r.method === 'GET')) req.flush(rIsUnread(req.request.url) ? { count: 0 } : []);
    }
  });
});
function rIsUnread(url: string): boolean { return url.includes('unread-count'); }
