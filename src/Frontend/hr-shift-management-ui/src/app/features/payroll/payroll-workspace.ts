import { Component, ViewEncapsulation, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { PayrollSession } from './payroll-session';

@Component({
  selector: 'app-payroll-workspace',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  providers: [PayrollSession],
  encapsulation: ViewEncapsulation.None,
  styleUrl: './payroll.scss',
  styles: `
    .payroll-workspace .payroll-tabs {
      display: flex; gap: .5rem; flex-wrap: wrap; border-bottom: 1px solid var(--pay-line);
    }
    .payroll-workspace .payroll-tabs a {
      color: var(--pay-muted); border-bottom: 3px solid transparent;
      padding: .7rem .9rem; font-weight: 650; text-decoration: none;
    }
    .payroll-workspace .payroll-tabs a.current {
      color: var(--pay-primary); border-color: var(--pay-primary);
      background: #eef0ff; border-radius: .45rem .45rem 0 0;
    }
    @media (max-width: 600px) {
      .payroll-workspace .payroll-tabs { gap: .2rem; }
      .payroll-workspace .payroll-tabs a { padding: .6rem; font-size: .82rem; }
    }
  `,
  template: `
    <section class="payroll-workspace">
      @if (session.valid()) {
        <nav class="payroll-tabs" aria-label="Quản lý tiền lương">
          <a routerLink="salary-rates" routerLinkActive="current" ariaCurrentWhenActive="page">Thiết lập mức lương</a>
          <a routerLink="preview" routerLinkActive="current" ariaCurrentWhenActive="page">Tính lương</a>
          <a routerLink="history" routerLinkActive="current" ariaCurrentWhenActive="location">Lịch sử bảng lương</a>
        </nav>
        <router-outlet />
      } @else {
        <p class="pay-state" role="status">Phiên làm việc đã thay đổi. Vui lòng <a routerLink="/login">đăng nhập lại</a>.</p>
      }
    </section>
  `,
})
export class PayrollWorkspace {
  protected readonly session = inject(PayrollSession);
}
