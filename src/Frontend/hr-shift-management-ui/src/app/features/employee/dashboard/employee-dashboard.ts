import { CommonModule } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { formatVietnamTime, vietnamDate } from '../../../shared/time/vietnam-time';
import { EmployeeDashboardResponse, EmployeeTodayShift } from './employee-dashboard.model';
import { EmployeeDashboardService } from './employee-dashboard.service';

const vnClockFormatter = new Intl.DateTimeFormat('vi-VN', {
  timeZone: 'Asia/Ho_Chi_Minh',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
});

const vnDateFullFormatter = new Intl.DateTimeFormat('vi-VN', {
  timeZone: 'Asia/Ho_Chi_Minh',
  weekday: 'long',
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
});

@Component({
  selector: 'app-employee-dashboard',
  standalone: true,
  imports: [CommonModule, RouterLink],
  templateUrl: './employee-dashboard.html',
  styleUrl: './employee-dashboard.scss',
})
export class EmployeeDashboard implements OnInit {
  private readonly dashboardService = inject(EmployeeDashboardService);
  private readonly destroyRef = inject(DestroyRef);

  readonly loading = signal(true);
  readonly errorMessage = signal('');
  readonly data = signal<EmployeeDashboardResponse | null>(null);

  readonly displayName = computed(() => {
    const profileName = this.data()?.profile.fullName;
    if (profileName) return profileName;
    try {
      const user = JSON.parse(localStorage.getItem('user') || '{}');
      return user.fullName || 'Nhân viên';
    } catch {
      return 'Nhân viên';
    }
  });

  readonly todayDisplay = computed(() => {
    const raw = this.data()?.today || vietnamDate(Date.now());
    const parsed = new Date(`${raw}T12:00:00+07:00`);
    if (Number.isNaN(parsed.getTime())) return raw;
    const text = vnDateFullFormatter.format(parsed);
    return text.charAt(0).toUpperCase() + text.slice(1);
  });

  readonly todayStatusSummary = computed(() => {
    const shifts = this.data()?.todayShifts ?? [];
    if (shifts.length === 0) return 'Không có ca làm việc hôm nay';
    const inProgress = shifts.find(s => s.attendanceStatusCode === 'InProgress');
    if (inProgress) return `Đang trong ca: ${inProgress.shiftName}`;
    const notCheckedIn = shifts.find(s => s.attendanceStatusCode === 'NotCheckedIn');
    if (notCheckedIn) return `Chưa check-in: ${notCheckedIn.shiftName}`;
    const checkedOut = shifts.filter(s =>
      s.attendanceStatusCode === 'CheckedOut' || s.attendanceStatusCode === 'ManualAdjusted').length;
    if (checkedOut === shifts.length) return 'Đã hoàn thành tất cả ca hôm nay';
    return shifts[0].attendanceStatusLabel;
  });

  ngOnInit(): void {
    this.loadDashboard();
  }

  loadDashboard(): void {
    this.loading.set(true);
    this.errorMessage.set('');

    this.dashboardService.getDashboard()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.data.set(response);
          this.loading.set(false);
        },
        error: (err: unknown) => {
          this.errorMessage.set(this.readError(err));
          this.loading.set(false);
        },
      });
  }

  formatTime(value: string | null | undefined): string {
    if (!value) return '—';
    return value.slice(0, 5);
  }

  formatDate(isoDate: string | null | undefined): string {
    if (!isoDate) return '—';
    return isoDate.split('-').reverse().join('/');
  }

  formatClockUtc(utcIso: string | null | undefined): string {
    if (!utcIso) return '—';
    const parsed = new Date(utcIso);
    return Number.isNaN(parsed.getTime()) ? '—' : vnClockFormatter.format(parsed);
  }

  formatDateTimeUtc(utcIso: string | null | undefined): string {
    if (!utcIso) return '—';
    return formatVietnamTime(utcIso);
  }

  formatWorkingDuration(totalMinutes: number): string {
    const hours = Math.floor(totalMinutes / 60);
    const minutes = totalMinutes % 60;
    if (hours === 0 && minutes === 0) return '0 giờ';
    if (minutes === 0) return `${hours} giờ`;
    return `${hours}g ${minutes}p`;
  }

  todayBadgeClass(shift: EmployeeTodayShift): string {
    switch (shift.attendanceStatusCode) {
      case 'CheckedOut':
      case 'ManualAdjusted':
        return 'badge-success';
      case 'InProgress':
        return 'badge-info';
      case 'NotCheckedIn':
      case 'ExcusedAbsence':
        return 'badge-warning';
      case 'UnexcusedAbsence':
      case 'Cancelled':
        return 'badge-danger';
      default:
        return 'badge-neutral';
    }
  }

  requestBadgeClass(status: string): string {
    switch (status) {
      case 'Approved':
        return 'badge-success';
      case 'Rejected':
        return 'badge-danger';
      default:
        return 'badge-warning';
    }
  }

  private readError(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      if (typeof error.error?.message === 'string' && error.error.message.trim()) {
        return error.error.message;
      }
      if (error.status === 401) return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
      if (error.status === 403) return 'Tài khoản hiện tại không có quyền xem trang tổng quan nhân viên.';
      if (error.status === 0) return 'Không kết nối được với máy chủ. Vui lòng thử lại.';
    }
    return 'Không thể tải dữ liệu tổng quan. Vui lòng thử lại.';
  }
}

