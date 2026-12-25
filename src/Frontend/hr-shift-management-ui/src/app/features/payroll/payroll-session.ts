import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { EMPTY, MonoTypeOperatorFunction, Subject, catchError, filter, fromEvent, merge, takeUntil, throwError } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class PendingPayrollOperations {
  private identity = this.currentIdentity();
  readonly payroll = new Set<string>();
  readonly rates = new Set<string>();

  constructor() {
    fromEvent(window, 'workmate:session-change').subscribe(() => this.clear());
    fromEvent(window, 'storage').subscribe(() => this.synchronize());
  }
  synchronize(): void {
    if (this.identity !== this.currentIdentity()) this.clear();
  }
  private clear(): void {
    this.payroll.clear();
    this.rates.clear();
    this.identity = this.currentIdentity();
  }
  private currentIdentity(): string {
    return JSON.stringify([localStorage.getItem('access_token'), localStorage.getItem('user')]);
  }
}

@Injectable()
export class PayrollSession {
  private readonly token = localStorage.getItem('access_token');
  private readonly account = localStorage.getItem('user');
  private readonly ended = new Subject<void>();
  private readonly active = signal(!!this.token);
  readonly valid = this.active.asReadonly();
  private readonly pending = inject(PendingPayrollOperations);
  readonly unresolvedPayroll = this.pending.payroll;
  readonly unresolvedRates = this.pending.rates;

  constructor() {
    this.pending.synchronize();
    const listeners = merge(fromEvent(window, 'storage'), fromEvent(window, 'focus')).subscribe(() => this.check());
    const changed = fromEvent(window, 'workmate:session-change').subscribe(() => this.end());
    inject(DestroyRef).onDestroy(() => {
      listeners.unsubscribe();
      changed.unsubscribe();
      this.end();
    });
  }

  check(): boolean {
    if (this.token !== localStorage.getItem('access_token') || this.account !== localStorage.getItem('user')) this.end();
    return this.active();
  }

  guard<T>(): MonoTypeOperatorFunction<T> {
    return source => source.pipe(takeUntil(this.ended), filter(() => this.check()),
      catchError((error: unknown) => this.check() ? throwError(() => error) : EMPTY));
  }

  private end(): void {
    this.active.set(false);
    this.ended.next();
  }
}
