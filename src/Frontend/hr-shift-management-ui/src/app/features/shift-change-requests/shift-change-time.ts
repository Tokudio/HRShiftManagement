import { EmployeeSchedule } from '../../core/services/my-schedule.service';
import { vietnamDate, vietnamLocalToUtc } from '../../shared/time/vietnam-time';

export interface WorkWeek {
  from: string;
  to: string;
}

export interface ScheduleOption extends EmployeeSchedule {
  start: Date;
  end: Date;
}

export function currentWorkWeek(now = Date.now()): WorkWeek {
  return workWeek(vietnamDate(now))!;
}

export function workWeek(value: string, weeks = 0): WorkWeek | null {
  const monday = calendarDay(value);
  if (!monday) return null;

  monday.setUTCDate(monday.getUTCDate() - (monday.getUTCDay() + 6) % 7 + weeks * 7);
  const sunday = new Date(monday);
  sunday.setUTCDate(sunday.getUTCDate() + 6);
  if (monday.getUTCFullYear() < 1 || sunday.getUTCFullYear() > 9999) return null;

  return { from: monday.toISOString().slice(0, 10), to: sunday.toISOString().slice(0, 10) };
}

export function formatWorkDate(value: string): string {
  if (!calendarDay(value)) return '—';
  return value.split('-').reverse().join('/');
}

export function isNonEmptyGuid(value: unknown): value is string {
  return typeof value === 'string' &&
    /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value) &&
    value !== '00000000-0000-0000-0000-000000000000';
}

export function scheduleOption(item: EmployeeSchedule): ScheduleOption | null {
  if (!item || typeof item.shiftName !== 'string') return null;
  const startTime = timeOfDay(item.startTime);
  const endTime = timeOfDay(item.endTime);
  const endDay = calendarDay(item.workDate);
  if (!isNonEmptyGuid(item.shiftAssignmentId) || !startTime || !endTime || !endDay) return null;

  if (endTime.seconds < startTime.seconds) endDay.setUTCDate(endDay.getUTCDate() + 1);
  const start = shiftInstant(item.workDate, startTime);
  const end = shiftInstant(endDay.toISOString().slice(0, 10), endTime);
  return start && end && end > start ? { ...item, start, end } : null;
}

function calendarDay(value: string): Date | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return null;
  const day = new Date(value + 'T00:00:00Z');
  return Number.isFinite(day.getTime()) && day.getUTCFullYear() > 0 &&
    day.toISOString().slice(0, 10) === value ? day : null;
}

function timeOfDay(value: string): { minute: string; seconds: number } | null {
  const parts = /^([01]\d|2[0-3]):([0-5]\d):([0-5]\d(?:\.\d{1,7})?)$/.exec(value);
  if (!parts) return null;
  const [, hour, minute, seconds] = parts;
  return { minute: hour + ':' + minute, seconds: Number(hour) * 3600 + Number(minute) * 60 + Number(seconds) };
}

function shiftInstant(day: string, time: { minute: string; seconds: number }): Date | null {
  const instant = vietnamLocalToUtc(day + 'T' + time.minute);
  // TimeOnly của lịch có giây. Giữ phần dưới phút khi so sánh thời điểm bắt đầu.
  const belowMinuteMs = Math.round((time.seconds % 60) * 1000);
  return instant ? new Date(instant.getTime() + belowMinuteMs) : null;
}
