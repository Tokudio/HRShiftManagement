import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { EMPTY, Subject, catchError, filter, fromEvent, merge, takeUntil, throwError } from 'rxjs';

@Injectable()
export class AchievementSession {
  private readonly token = localStorage.getItem('access_token');
  private readonly account = localStorage.getItem('user');
  private readonly ended = new Subject<void>();
  readonly active = signal(!!this.token);

  constructor() {
    const changes = fromEvent(window, 'workmate:session-change').subscribe(() => this.end());
    const storage = merge(fromEvent(window, 'storage'), fromEvent(window, 'focus')).subscribe(() => this.check());
    inject(DestroyRef).onDestroy(() => { changes.unsubscribe(); storage.unsubscribe(); this.end(); });
  }

  check(): boolean {
    if (this.token !== localStorage.getItem('access_token') || this.account !== localStorage.getItem('user')) this.end();
    return this.active();
  }

  guard<T>() {
    return (source: import('rxjs').Observable<T>) => source.pipe(takeUntil(this.ended), filter(() => this.check()),
      catchError((err: unknown) => this.check() ? throwError(() => err) : EMPTY));
  }

  private end(): void {
    this.active.set(false);
    this.ended.next();
  }
}
