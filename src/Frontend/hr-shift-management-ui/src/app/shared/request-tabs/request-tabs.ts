import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

@Component({
  selector: 'app-request-tabs',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav aria-label="Nghỉ phép và đổi ca">
      <a routerLink="/employee/leave-requests" routerLinkActive="active" ariaCurrentWhenActive="page">Nghỉ phép</a>
      <a routerLink="/employee/shift-change-requests" routerLinkActive="active" ariaCurrentWhenActive="page">Đổi ca</a>
    </nav>
  `,
  styles: `
    nav { display: flex; flex-wrap: wrap; gap: 4px 16px; border-bottom: 1px solid #e0e6ef; }
    a { padding: 10px 12px; color: #526178; text-decoration: none; font-weight: 600; }
    a:hover { color: #4438b5; }
    a.active { color: #4438b5; box-shadow: inset 0 -2px #4438b5; }
  `,
})
export class RequestTabs {}
