const timeZone = 'Asia/Ho_Chi_Minh';
const businessClock = new Intl.DateTimeFormat('en-GB', {
  timeZone, year: 'numeric', month: '2-digit', day: '2-digit',
  hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
});
const displayDate = new Intl.DateTimeFormat('vi-VN', {
  timeZone, year: 'numeric', month: '2-digit', day: '2-digit',
});
const displayClock = new Intl.DateTimeFormat('vi-VN', {
  timeZone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});
const dayMs = 86_400_000;

export function vietnamLocalToUtc(value: string): Date | null {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) return null;

  const local = `${value}:00`;
  const nominal = new Date(`${local}Z`);
  if (!Number.isFinite(nominal.getTime()) || nominal.toISOString().slice(0, 19) !== local) return null;

  // Lấy offset của múi giờ nghiệp vụ và đối chiếu lại ngày giờ nhập để tránh tự dời ngày.
  const nominalMs = nominal.getTime();
  const candidates = new Set<number>();
  for (const sample of [nominalMs - dayMs, nominalMs, nominalMs + dayMs]) {
    const offset = Date.parse(`${businessTime(sample)}Z`) - sample;
    const utc = nominalMs - offset;
    if (Number.isFinite(utc) && businessTime(utc) === local) candidates.add(utc);
  }

  const [utc] = candidates;
  return candidates.size === 1 ? new Date(utc) : null;
}

export function formatVietnamTime(value: string): string {
  const instant = new Date(value);
  if (!/(?:Z|[+-]\d{2}:\d{2})$/.test(value) || !Number.isFinite(instant.getTime())) return '—';
  return `${displayClock.format(instant)} · ${displayDate.format(instant)}`;
}

export function vietnamDate(instant: number): string {
  return businessTime(instant).slice(0, 10);
}

function businessTime(instant: number): string {
  const parts = Object.fromEntries(businessClock.formatToParts(instant).map(part => [part.type, part.value]));
  return `${parts['year'].padStart(4, '0')}-${parts['month']}-${parts['day']}T${parts['hour']}:${parts['minute']}:${parts['second']}`;
}
