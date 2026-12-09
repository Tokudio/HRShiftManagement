const timeZone = 'Asia/Ho_Chi_Minh';
const calendarDate = new Intl.DateTimeFormat('vi-VN', {
  timeZone, day: '2-digit', month: '2-digit', year: 'numeric',
});
const clockTime = new Intl.DateTimeFormat('vi-VN', {
  timeZone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});
const recordedTime = new Intl.DateTimeFormat('vi-VN', {
  timeZone, hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
});

export function formatVietnamDate(date: Date): string {
  return calendarDate.format(date);
}

export function formatWorkDate(workDate: string): string {
  // WorkDate là ngày lịch của ca, không phải timestamp UTC.
  const [year, month, day] = workDate.split('-');
  return `${day}/${month}/${year}`;
}

export function formatAttendanceTime(timestamp: string | null): string {
  if (timestamp === null) return '—';
  const date = new Date(timestamp);
  if (Number.isNaN(date.getTime())) return '—';
  // Date của JavaScript không giữ đủ bảy chữ số thập phân của datetime2(7).
  const fraction = timestamp.match(/T\d{2}:\d{2}:\d{2}\.(\d+)/)?.[1].replace(/0+$/, '');
  return `${recordedTime.format(date)}${fraction ? '.' + fraction : ''} · ${formatVietnamDate(date)}`;
}

export function formatScheduledHours(startUtc: string, endUtc: string): string {
  const start = new Date(startUtc);
  const end = new Date(endUtc);
  const overnight = formatVietnamDate(start) !== formatVietnamDate(end);
  return `${clockTime.format(start)} – ${clockTime.format(end)}${overnight ? ' (+1 ngày)' : ''}`;
}

export function formatWorkingMinutes(total: number | null): string {
  if (total === null) return '—';
  if (total < 60) return `${total} phút`;
  const hours = Math.floor(total / 60);
  const minutes = total % 60;
  return minutes === 0 ? `${hours} giờ` : `${hours} giờ ${minutes} phút`;
}
