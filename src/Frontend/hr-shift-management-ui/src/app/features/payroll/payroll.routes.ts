import { Routes } from '@angular/router';
import { PayrollWorkspace } from './payroll-workspace';

export const payrollRoutes: Routes = [{
  path: '', component: PayrollWorkspace, children: [
    { path: '', pathMatch: 'full', redirectTo: 'preview' },
    { path: 'salary-rates', title: 'Thiết lập mức lương | WORKMATE',
      loadComponent: () => import('./salary-rates').then(m => m.SalaryRates) },
    { path: 'preview', title: 'Tính lương | WORKMATE',
      loadComponent: () => import('./payroll-preview').then(m => m.PayrollPreview) },
    { path: 'history', title: 'Lịch sử bảng lương | WORKMATE',
      loadComponent: () => import('./payroll-history').then(m => m.PayrollHistory) },
    { path: 'history/:id', title: 'Chi tiết bảng lương | WORKMATE',
      loadComponent: () => import('./payroll-history').then(m => m.ConfirmedPayroll) },
  ],
}];
