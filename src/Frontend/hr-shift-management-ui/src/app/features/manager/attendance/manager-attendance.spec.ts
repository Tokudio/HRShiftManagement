import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { environment } from '../../../../environments/environment';
import { ManagerAttendance } from './manager-attendance';
import { ManagerAttendanceRow } from '../../../core/models/manager-attendance.model';

describe('Manager theo dõi giờ vào', () => {
  const url = `${environment.apiBaseUrl}/manager/attendance`;
  const onTime: ManagerAttendanceRow = {
    shiftAssignmentId: 'on-time', employeeId: 'employee', employeeName: 'Nguyễn Văn A',
    workDate: '2026-12-09', shiftName: 'Ca sáng', scheduledStartUtc: '2026-12-09T01:00:00Z',
    scheduledEndUtc: '2026-12-09T10:00:00Z', checkedInAtUtc: '2026-12-09T01:00:00Z',
    checkedOutAtUtc: '2026-12-09T10:00:00Z', isLate: false, status: 'Completed',
  };
  const late: ManagerAttendanceRow = {
    ...onTime, shiftAssignmentId: 'late', checkedInAtUtc: '2026-12-09T01:00:00.0000001Z', isLate: true,
  };

  function load() {
    TestBed.configureTestingModule({
      imports: [ManagerAttendance],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ManagerAttendance);
    fixture.detectChanges();
    http.expectOne(`${url}/employees`).flush([]);
    http.expectOne(r => r.url === url).flush({ items: [onTime, late], totalCount: 2, page: 1, pageSize: 20, hasMore: false });
    fixture.detectChanges();
    return { fixture, http, view: fixture.nativeElement as HTMLElement };
  }

  it('dùng kết quả Backend cho cả hai trạng thái và giữ chính xác phần lẻ giây', () => {
    const { http, view } = load();
    const rows = view.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('Đúng giờ');
    expect(rows[0].textContent).not.toContain('Đi muộn');
    expect(rows[1].textContent).toContain('Đi muộn');
    expect(rows[1].textContent).toContain('08:00:00.0000001 · 09/12/2026');
    http.verify();
  });

  it.each([['true', late, 'Đi muộn'], ['false', onTime, 'Đúng giờ']] as const)(
    'gửi bộ lọc %s lên Backend trước phân trang',
    async (value, row, label) => {
      const { fixture, http, view } = load();
      await fixture.whenStable();
      const input = view.querySelector<HTMLSelectElement>('#punctuality')!;
      input.value = value;
      input.dispatchEvent(new Event('change', { bubbles: true }));
      view.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
      const request = http.expectOne(r => r.url === url && r.params.get('isLate') === value);
      expect(request.request.params.get('page')).toBe('1');
      request.flush({ items: [row], totalCount: 1, page: 1, pageSize: 20, hasMore: false });
      fixture.detectChanges();
      expect(view.querySelectorAll('tbody tr')).toHaveLength(1);
      expect(view.querySelector('tbody')?.textContent).toContain(label);
      http.verify();
    },
  );

  it('xuất cùng bộ lọc, độ chính xác và nhãn đi muộn trong CSV', async () => {
    const { fixture, http } = load();
    const oldUrl = globalThis.URL;
    let csvBlob: Blob | undefined;
    // API tạo URL Blob không có trong DOM test.
    class TestUrl extends oldUrl {
      static override createObjectURL(blob: Blob): string { csvBlob = blob; return 'blob:test'; }
      static override revokeObjectURL(): void {}
    }
    vi.stubGlobal('URL', TestUrl);
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    try {
      fixture.componentInstance.punctuality = 'true';
      const exporting = fixture.componentInstance.exportReport();
      const request = http.expectOne(r => r.url === url && r.params.get('pageSize') === '100');
      expect(request.request.params.get('isLate')).toBe('true');
      request.flush({ items: [late], totalCount: 1, page: 1, pageSize: 100, hasMore: false });
      await exporting;
      expect(click).toHaveBeenCalledOnce();
      const csv = await new Promise<string>((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result));
        reader.onerror = reject;
        reader.readAsText(csvBlob!);
      });
      expect(csv).toContain('Đi muộn');
      expect(csv).toContain('08:00:00.0000001');
      http.verify();
    } finally {
      vi.runOnlyPendingTimers();
      vi.useRealTimers();
      click.mockRestore();
      vi.unstubAllGlobals();
    }
  });
});
