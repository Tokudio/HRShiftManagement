import { formatLeaveTime, vietnamLocalToUtc } from './leave-request-time';

describe('Múi giờ nghỉ phép', () => {
  it('diễn giải ngày giờ nhập theo Việt Nam và gửi UTC có Z', () => {
    expect(vietnamLocalToUtc('2026-12-04T08:00')?.toISOString()).toBe('2026-12-04T01:00:00.000Z');
  });

  it('hiển thị khoảng qua ngày tại Việt Nam từ hai timestamp UTC', () => {
    expect(vietnamLocalToUtc('2027-01-16T00:15')?.toISOString()).toBe('2027-01-15T17:15:00.000Z');
    expect(formatLeaveTime('2027-01-15T16:45:00Z')).toBe('23:45 · 15/01/2027');
    expect(formatLeaveTime('2027-01-15T17:15:00+00:00')).toBe('00:15 · 16/01/2027');
  });

  it.each([
    '', '2027-02-29T08:00', '2027-04-31T08:00', '2027-01-15T24:00', '2027-01-15T08:60', '2027-01-15T08:00Z',
  ])('từ chối ngày giờ nhập không hợp lệ %s', input => {
    expect(vietnamLocalToUtc(input)).toBeNull();
  });

  it('hiển thị an toàn khi API trả timestamp thiếu offset hoặc sai định dạng', () => {
    expect(formatLeaveTime('2027-01-15T08:00:00')).toBe('—');
    expect(formatLeaveTime('invalid')).toBe('—');
  });
});
