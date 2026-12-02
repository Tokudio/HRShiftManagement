import { formatVietnamTime } from '../../shared/time/vietnam-time';
import { currentWorkWeek, formatWorkDate, scheduleOption, workWeek } from './shift-change-time';

const shift = {
  shiftAssignmentId: '00000000-0000-0000-0000-000000000001',
  workDate: '2026-12-07', shiftName: 'Ca kiểm thử', startTime: '09:15:30', endTime: '17:45:00',
};

describe('Tuần làm việc và múi giờ đổi ca', () => {
  it('dùng ngày Việt Nam khi UTC và New York vẫn là Chủ nhật', () => {
    const instant = Date.parse('2026-12-06T18:30:00Z');
    expect(new Intl.DateTimeFormat('en', { timeZone: 'America/New_York', weekday: 'long' }).format(instant))
      .toBe('Sunday');
    expect(currentWorkWeek(instant)).toEqual({ from: '2026-12-07', to: '2026-12-13' });
  });

  it.each(['2026-12-28', '2027-01-03'])('giữ Thứ Hai tới Chủ nhật qua giao năm từ %s', day => {
    expect(workWeek(day)).toEqual({ from: '2026-12-28', to: '2027-01-03' });
    expect(workWeek(day, 1)).toEqual({ from: '2027-01-04', to: '2027-01-10' });
    expect(workWeek(day, -1)).toEqual({ from: '2026-12-21', to: '2026-12-27' });
  });

  it('chuyển tuần qua tháng và nhận diện ngày sai', () => {
    expect(workWeek('2026-11-30')).toEqual({ from: '2026-11-30', to: '2026-12-06' });
    expect(workWeek('2026-02-29')).toBeNull();
    expect(formatWorkDate('2026-12-07')).toBe('07/12/2026');
  });

  it('giữ phần giây của ca thông thường', () => {
    const option = scheduleOption(shift);
    expect(option?.start.toISOString()).toBe('2026-12-07T02:15:30.000Z');
    expect(option?.end.toISOString()).toBe('2026-12-07T10:45:00.000Z');
  });

  it('ca qua nửa đêm có hai ngày địa phương, hiển thị snapshot UTC theo Việt Nam', () => {
    const option = scheduleOption({ ...shift, startTime: '22:00:00', endTime: '06:00:00' });
    expect(option?.start.toISOString()).toBe('2026-12-07T15:00:00.000Z');
    expect(option?.end.toISOString()).toBe('2026-12-07T23:00:00.000Z');
    expect(formatVietnamTime('2026-12-07T15:00:00Z')).toBe('22:00 · 07/12/2026');
    expect(formatVietnamTime('2026-12-07T23:00:00Z')).toBe('06:00 · 08/12/2026');
  });

  it('không tạo lựa chọn từ mã rỗng, thời gian sai hoặc ca có hai mốc bằng nhau', () => {
    expect(scheduleOption({ ...shift, shiftAssignmentId: '00000000-0000-0000-0000-000000000000' })).toBeNull();
    expect(scheduleOption({ ...shift, startTime: '24:00:00' })).toBeNull();
    expect(scheduleOption({ ...shift, endTime: shift.startTime })).toBeNull();
  });
});
