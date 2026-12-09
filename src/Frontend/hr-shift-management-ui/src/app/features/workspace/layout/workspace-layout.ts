import { CommonModule } from '@angular/common';
import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';

import {
  ActivatedRoute,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet
} from '@angular/router';
import { filter, map } from 'rxjs';

import { AuthService } from '../../../core/services/auth.service';
import { WorkspaceIcon, WorkspaceIconName } from '../../../shared/workspace-icon/workspace-icon';
import { NotificationBell } from '../../notifications/notification-bell';

// Cau truc mot muc trong Sidebar
interface WorkmateLink {
  label: string;
  icon: string;
  path?: string;
  relatedPath?: string;
}

@Component({
  selector: 'app-workspace-layout',
  standalone: true,

  imports: [
    CommonModule,
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    NotificationBell,
    WorkspaceIcon
  ],

  templateUrl: './workspace-layout.html',
  styleUrl: './workspace-layout.scss'
})
export class WorkspaceLayout {

  private activatedRoute = inject(ActivatedRoute);
  private router = inject(Router);
  private authService = inject(AuthService);
  protected readonly activePath = toSignal(this.router.events.pipe(
    filter(event => event instanceof NavigationEnd),
    map(event => event.urlAfterRedirects.split(/[?#]/, 1)[0]),
  ), { initialValue: this.router.url.split(/[?#]/, 1)[0] });

  // Xac dinh giao dien Manager hay Employee
  role: 'manager' | 'employee' =
    this.activatedRoute.snapshot.data['workspace'] === 'employee'
      ? 'employee'
      : 'manager';

  name = 'Người dùng';
  mobileNavigationOpen = false;

  // ============================================
  // MENU MANAGER
  // ============================================

  managerLinks: WorkmateLink[] = [
    {
      label: 'Tổng quan',
      icon: '▦',
      path: '/manager/dashboard'
    },
    {
      label: 'Nhân viên',
      icon: '♙',
      path: '/manager/employees'
    },
    {
      label: 'Ca & lịch làm việc',
      icon: '▤',
      path: '/manager/shifts'
    },
    {
      label: 'Phân nhân viên vào ca',
      icon: '▦',
      path: '/manager/schedule'
    },
    {
      label: 'Chấm công',
      icon: '◷',
      path: '/manager/attendance'
    },
    {
      label: 'Nghỉ phép & đổi ca',
      icon: '▣',
      path: '/manager/leave-requests'
    },
    {
      label: 'Lương & hiệu suất',
      icon: '▥'
    },
    {
      label: 'Báo cáo',
      icon: '▤'
    }
  ];

  // ============================================
  // MENU EMPLOYEE
  // ============================================

  employeeLinks: (Omit<WorkmateLink, 'icon'> & { icon: WorkspaceIconName })[] = [
    {
      label: 'Tổng quan',
      icon: 'overview',
      path: '/employee/dashboard'
    },
    {
      label: 'Lịch làm việc',
      icon: 'calendar',
      path: '/employee/schedule'
    },
    {
      label: 'Chấm công',
      icon: 'clock',
      path: '/employee/attendance'
    },
    {
      label: 'Nghỉ phép & đổi ca',
      icon: 'requests',
      path: '/employee/leave-requests',
      relatedPath: '/employee/shift-change-requests'
    },
    {
      label: 'Thông báo',
      icon: 'bell',
      path: '/employee/notifications'
    },
    {
      label: 'Đồng bộ lịch cá nhân',
      icon: 'sync'
    }
  ];

  // ============================================
  // LAY THONG TIN NGUOI DUNG
  // ============================================

  constructor() {
    try {
      const userJson = localStorage.getItem('user');

      if (userJson) {
        const user = JSON.parse(userJson);
        this.name = user.fullName || 'Người dùng';
      }
    } catch {
      this.name = 'Người dùng';
    }
  }

  // ============================================
  // LAY MENU THEO VAI TRO
  // ============================================

  get links(): WorkmateLink[] {
    return this.role === 'manager'
      ? this.managerLinks
      : this.employeeLinks;
  }

  isRelatedPathActive(item: WorkmateLink): boolean {
    return item.relatedPath === this.activePath();
  }

  isEmployeeLinkActive(item: WorkmateLink): boolean {
    return item.path === this.activePath() || this.isRelatedPathActive(item);
  }

  toggleNavigation(sidebar: HTMLElement, trigger: HTMLElement): void {
    if (this.mobileNavigationOpen) {
      this.closeNavigation(trigger);
      return;
    }

    this.mobileNavigationOpen = true;
    requestAnimationFrame(() => {
      if (this.mobileNavigationOpen) sidebar.querySelector('a')?.focus();
    });
  }

  closeNavigation(focusTarget: HTMLElement): void {
    if (!this.mobileNavigationOpen) return;
    this.mobileNavigationOpen = false;
    focusTarget.focus();
  }

  skipToContent(event: Event, main: HTMLElement): void {
    event.preventDefault();
    this.mobileNavigationOpen = false;
    main.focus();
  }

  // ============================================
  // TIEU DE TRANG
  // ============================================

  get title(): string {
    const path = this.router.url;
    
    if (path.includes('/manager/leave-requests')) {
      return 'Duyệt nghỉ phép';
    }

    if (path.includes('/manager/attendance')) {
      return 'Theo dõi chấm công';
    }

    if (path.includes('/employee/notifications')) {
      return 'Thông báo';
    }

    if (path.includes('/employee/attendance')) {
      return 'Chấm công';
    }

    if (path.includes('/employee/leave-requests') || path.includes('/employee/shift-change-requests')) {
      return 'Nghỉ phép & đổi ca';
    }

    if (path.includes('/employees/new')) {
      return 'Tạo hồ sơ nhân viên';
    }

    if (
      path.includes('/employees/') &&
      path.includes('/edit')
    ) {
      return 'Chỉnh sửa hồ sơ';
    }

    if (path.includes('/employees')) {
      return 'Nhân viên';
    }

    if (path.includes('/schedule')) {
      return this.role === 'manager'
        ? 'Phân nhân viên vào ca'
        : 'Lịch làm việc của tôi';
    }

    if (path.includes('/shifts')) {
      return 'Quản lý ca làm việc';
    }

    return this.role === 'manager'
      ? 'Tổng quan Manager'
      : 'Tổng quan Nhân viên';
  }

  // ============================================
  // CHU CAI DAI DIEN CHO AVATAR
  // ============================================

  get initials(): string {
    return this.name.trim().charAt(0).toUpperCase() || 'U';
  }

  // ============================================
  // DANG XUAT
  // ============================================

  logout(): void {
    this.authService.logout().subscribe({
      next: () => {
        this.router.navigate(['/login']);
      },
      error: () => {
        this.router.navigate(['/login']);
      }
    });
  }
}
