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
    nav { display: flex; flex-wrap: wrap; gap: .375rem; border-bottom: 1px solid var(--ew-border); }
    a {
      display: inline-flex;
      align-items: center;
      min-height: var(--ew-control, 2.75rem);
      padding-inline: 1rem;
      border-bottom: 2px solid transparent;
      color: var(--ew-muted, #53627a);
      text-decoration: none;
      font-size: .9375rem;
      font-weight: 650;
    }
    a:hover, a.active { color: var(--ew-primary-hover, #4338ca); }
    a.active { border-color: var(--ew-primary, #4f46e5); }
  `,
})
export class RequestTabs {}
