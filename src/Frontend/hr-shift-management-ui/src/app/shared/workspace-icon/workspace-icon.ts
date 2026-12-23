import { Component, input } from '@angular/core';

const paths = {
  brand: 'M2 6l4 12 6-9 6 9 4-12',
  overview: 'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  calendar: 'M3 5h18v16H3z M7 3v4 M17 3v4 M3 10h18 M7 14h2 M12 14h2 M7 17h2',
  clock: 'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0z M12 6v6l4 2',
  requests: 'M5 3h10l4 4v14H5z M14 3v5h5 M8 12h8 M8 16h6',
  bell: 'M18 8a6 6 0 0 0-12 0c0 6-3 7-3 9h18c0-2-3-3-3-9z M10 20a2 2 0 0 0 4 0',
  message: 'M21 11.5a8.38 8.38 0 0 1-.9 3.8 8.5 8.5 0 0 1-7.6 4.7 8.38 8.38 0 0 1-3.8-.9L3 21l1.9-5.7a8.38 8.38 0 0 1-.9-3.8 8.5 8.5 0 0 1 4.7-7.6 8.38 8.38 0 0 1 3.8-.9h.5a8.48 8.48 0 0 1 8 8v.5z',
  sync: 'M20 6v5h-5 M4 18v-5h5 M20 11a8 8 0 0 0-13-5 M4 13a8 8 0 0 0 13 5',
  menu: 'M4 6h16 M4 12h16 M4 18h16',
  logout: 'M10 4H4v16h6 M8 12h13 M17 8l4 4-4 4',
  left: 'M15 5l-7 7 7 7',
  right: 'M9 5l7 7-7 7',
  plus: 'M3 5h18v16H3z M7 3v4 M17 3v4 M3 10h18 M12 13v5 M9.5 15.5h5',
  update: 'M5 17l-1 4 4-1L20 8l-3-3z M15 7l3 3 M5 5h6',
  remove: 'M3 5h18v16H3z M7 3v4 M17 3v4 M3 10h18 M9 15h6',
} as const;

export type WorkspaceIconName = keyof typeof paths;

@Component({
  selector: 'app-workspace-icon',
  template: `
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7"
      stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">
      <path [attr.d]="path()" />
    </svg>
  `,
  styles: ':host { display: inline-flex; flex: none; } svg { width: 1.2em; height: 1.2em; }',
})
export class WorkspaceIcon {
  readonly name = input.required<WorkspaceIconName>();
  protected path = () => paths[this.name()];
}
