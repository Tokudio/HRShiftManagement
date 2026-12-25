import { inject } from '@angular/core';

import {
  CanActivateFn,
  Router,
  Routes
} from '@angular/router';

import {
  authGuard,
  adminGuard,
  employeeGuard
} from './core/guards/auth-guard';


// ============================================
// GUARD - CHI MANAGER DUOC TRUY CAP
// ============================================

const managerGuard: CanActivateFn = () => {

  const router = inject(Router);

  const token = localStorage.getItem('access_token');
  const userJson = localStorage.getItem('user');

  if (!token || !userJson) {
    return router.createUrlTree(['/login']);
  }

  try {

    const user = JSON.parse(userJson);

    const role = String(user.role || '')
      .trim()
      .toLowerCase();

    // Manager duoc phep truy cap
    if (role === 'manager') {
      return true;
    }

    // Admin chuyen ve trang Admin
    if (role === 'admin') {
      return router.createUrlTree([
        '/admin/dashboard'
      ]);
    }

    // Employee chuyen ve trang tong quan
    if (role === 'employee') {
      return router.createUrlTree([
        '/employee/dashboard'
      ]);
    }

    return router.createUrlTree(['/login']);

  } catch {

    return router.createUrlTree(['/login']);

  }
};


// ============================================
// DANH SACH ROUTES
// ============================================

export const routes: Routes = [

  // ==========================================
  // 1. DANG NHAP
  // ==========================================

  {
    path: 'login',

    loadComponent: () =>
      import('./features/auth/login/login')
        .then(m => m.Login)
  },


  // ==========================================
  // 2. DANG KY
  // ==========================================

  {
    path: 'register',

    loadComponent: () =>
      import('./features/auth/register/register')
        .then(m => m.Register)
  },


  // ==========================================
  // 3. MANAGER WORKSPACE
  // ==========================================

  {
    path: 'manager',

    canActivate: [managerGuard],

    data: {
      workspace: 'manager'
    },

    loadComponent: () =>
      import(
        './features/workspace/layout/workspace-layout'
      ).then(m => m.WorkspaceLayout),

    children: [

      {
        path: 'payroll',
        canActivate: [managerGuard],
        loadChildren: () => import('./features/payroll/payroll.routes').then(m => m.payrollRoutes)
      },

      // ========================================
      // TRANG MAC DINH MANAGER
      // ========================================

      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard'
      },


      // ========================================
      // TONG QUAN MANAGER
      // ========================================

      {
        path: 'dashboard',

        loadComponent: () =>
          import(
            './features/manager/dashboard/manager-dashboard'
          ).then(m => m.ManagerDashboard)
      },


      // ========================================
      // US 1.5 - DANH SACH NHAN VIEN
      // ========================================

      {
        path: 'employees',

        loadComponent: () =>
          import(
            './features/manager/employees/employee-list'
          ).then(m => m.EmployeeList)
      },


      // ========================================
      // US 1.5 - THEM HO SO NHAN VIEN
      // ========================================

      {
        path: 'employees/new',

        loadComponent: () =>
          import(
            './features/manager/employees/employee-form'
          ).then(m => m.EmployeeForm)
      },


      // ========================================
      // US 1.6 - CHINH SUA HO SO NHAN VIEN
      // ========================================

      {
        path: 'employees/:id/edit',

        loadComponent: () =>
          import(
            './features/manager/employees/employee-form'
          ).then(m => m.EmployeeForm)
      },


      // ========================================
      // US 2.1 - QUAN LY CA LAM VIEC
      // ========================================

      {
        path: 'shifts',

        loadComponent: () =>
          import('./features/shifts/shifts')
            .then(m => m.Shifts)
      },


      // ========================================
      // US 2.2 - PHAN NHAN VIEN VAO CA
      // ========================================

      {
        path: 'schedule',

        loadComponent: () =>
          import('./features/schedule/schedule')
            .then(m => m.Schedule)
      },


      // US 3.3 - Theo dõi dữ liệu chấm công
      {
        path: 'attendance',
        loadComponent: () =>
          import('./features/manager/attendance/manager-attendance')
            .then(m => m.ManagerAttendance)
      },

      // US 4.2 - Duyệt hoặc từ chối đơn nghỉ phép & đổi ca
      {
        path: 'leave-requests',
        loadComponent: () =>
          import('./features/manager/leave-requests/manager-leave-requests')
            .then(m => m.ManagerLeaveRequests)
      },

      // US 5.3 - Theo dõi hiệu suất nhân viên
      {
        path: 'performance',
        loadComponent: () =>
          import('./features/manager/performance/manager-performance')
            .then(m => m.ManagerPerformance)
      },

      // US 6.1 - Xem báo cáo nhân sự
      {
        path: 'reports',
        loadComponent: () =>
          import('./features/manager/reports/hr-report')
            .then(m => m.HrReport)
      },

      {
        path: 'internal-posts',
        loadComponent: () =>
          import('./features/internal-posts/internal-posts')
            .then(m => m.InternalPosts)
      },

      {
        path: 'badges',
        loadComponent: () =>
          import('./features/achievements/admin-badges')
            .then(m => m.AdminBadges)
      },

      {
        path: 'messages',
        loadComponent: () =>
          import('./features/messages/admin-messages')
            .then(m => m.AdminMessages)
      }

    ]
  },


  // ==========================================
  // 4. EMPLOYEE WORKSPACE
  // ==========================================

  {
    path: 'employee',

    canActivate: [employeeGuard],

    data: {
      workspace: 'employee'
    },

    loadComponent: () =>
      import(
        './features/workspace/layout/workspace-layout'
      ).then(m => m.WorkspaceLayout),

    children: [

      // ========================================
      // TRANG MAC DINH EMPLOYEE
      // ========================================

      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard'
      },


      // ========================================
      // TONG QUAN EMPLOYEE
      // ========================================

      {
        path: 'dashboard',
        loadComponent: () =>
          import('./features/employee/dashboard/employee-dashboard')
            .then(m => m.EmployeeDashboard)
      },


      // ========================================
      // US 2.3 - XEM LICH LAM VIEC CA NHAN
      // ========================================

      {
        path: 'schedule',

        loadComponent: () =>
          import(
            './features/my-schedule/my-schedule'
          ).then(m => m.MySchedule)
      },
      {
        path: 'notifications',
        loadComponent: () =>
          import('./features/notifications/notifications').then(m => m.Notifications)
      },
      {
        path: 'messages',
        canActivate: [employeeGuard],
        loadComponent: () =>
          import('./features/messages/employee-messages').then(m => m.EmployeeMessages)
      },
      {
        path: 'attendance',
        loadComponent: () =>
          import('./features/attendance/attendance').then(m => m.Attendance)
      },
      {
        path: 'leave-requests',
        loadComponent: () =>
          import('./features/leave-requests/leave-requests').then(m => m.LeaveRequests)
      },
      {
        path: 'achievements',
        canActivate: [employeeGuard],
        loadComponent: () => import('./features/achievements/employee-achievements').then(m => m.EmployeeAchievements)
      },
      {
        path: 'achievements/leaderboard',
        canActivate: [employeeGuard],
        data: { leaderboard: true },
        loadComponent: () => import('./features/achievements/employee-achievements').then(m => m.EmployeeAchievements)
      },
      {
        path: 'shift-change-requests',
        loadComponent: () =>
          import('./features/shift-change-requests/shift-change-requests').then(m => m.ShiftChangeRequests)
      },

      {
        path: 'internal-posts',
        loadComponent: () =>
          import('./features/internal-posts/internal-posts')
            .then(m => m.InternalPosts)
      }

    ]
  },


  // ==========================================
  // 5. ADMIN WORKSPACE
  // ==========================================

  {
    path: 'admin',

    canActivate: [adminGuard],

    loadComponent: () =>
      import(
        './features/Admin/layout/admin-layout'
      ).then(m => m.AdminLayout),

    children: [

      // ========================================
      // TRANG MAC DINH ADMIN
      // ========================================

      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard'
      },


      // ========================================
      // TONG QUAN ADMIN
      // ========================================

      {
        path: 'dashboard',

        loadComponent: () =>
          import(
            './features/Admin/dashboard/dashboard'
          ).then(m => m.Dashboard)
      },


      // ========================================
      // QUAN LY TAI KHOAN NGUOI DUNG
      // ========================================

      {
        path: 'badges',
        canActivate: [adminGuard],
        loadComponent: () => import('./features/achievements/admin-badges').then(m => m.AdminBadges)
      },
      {
        path: 'messages',
        canActivate: [adminGuard],
        loadComponent: () => import('./features/messages/admin-messages').then(m => m.AdminMessages)
      },
      {
        path: 'users',
        loadComponent: () =>
          import(
            './features/Admin/user/users'
          ).then(m => m.Users)
      },

      {
        path: 'internal-posts',
        loadComponent: () =>
          import('./features/internal-posts/internal-posts')
            .then(m => m.InternalPosts)
      }

    ]
  },


  // ==========================================
  // 6. CAC ROUTE CU
  // GIU TUONG THICH VOI CODE HIEN TAI
  // ==========================================

  {
    path: 'shifts',
    pathMatch: 'full',
    redirectTo: 'manager/shifts'
  },

  {
    path: 'schedule',
    pathMatch: 'full',
    redirectTo: 'manager/schedule'
  },

  {
    path: 'my-schedule',
    pathMatch: 'full',
    redirectTo: 'employee/schedule'
  },


  // ==========================================
  // 7. TRANG HOME CU
  // ==========================================

  {
    path: 'home',

    canActivate: [authGuard],

    loadComponent: () =>
      import('./features/home/home')
        .then(m => m.Home)
  },


  // ==========================================
  // 8. ROUTE MAC DINH
  // ==========================================

  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'login'
  },


  // ==========================================
  // 9. ROUTE KHONG TON TAI
  // ==========================================

  {
    path: '**',
    redirectTo: 'login'
  }

];