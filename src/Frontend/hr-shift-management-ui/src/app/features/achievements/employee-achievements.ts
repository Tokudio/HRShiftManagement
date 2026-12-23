import { Component, DestroyRef, ViewEncapsulation, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink, RouterLinkActive } from '@angular/router';
import { Subscription } from 'rxjs';
import { AchievementApi, Award, Leader, Page, Summary, achievementError, imageUrl, localDay, points } from './achievement-api';
import { AchievementSession } from './achievement-session';

@Component({
  selector: 'app-employee-achievements',
  imports: [RouterLink, RouterLinkActive],
  providers: [AchievementSession],
  encapsulation: ViewEncapsulation.None,
  styleUrl: './achievement.scss',
  templateUrl: './employee-achievements.html',
})
export class EmployeeAchievements {
  private readonly api = inject(AchievementApi);
  private readonly destroy = inject(DestroyRef);
  readonly session = inject(AchievementSession);
  readonly leaderboard = inject(ActivatedRoute).snapshot.data['leaderboard'] === true;
  readonly summary = signal<Summary | null>(null);
  readonly collection = signal<Page<Award> | null>(null);
  readonly rankings = signal<Page<Leader> | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly summaryError = signal('');
  readonly image = imageUrl;
  readonly day = localDay;
  readonly points = points;
  private request?: Subscription;
  private summaryRequest?: Subscription;
  private page = 1;

  constructor() {
    this.load();
    if (!this.leaderboard) this.loadSummary();
  }

  load(page = this.page): void {
    if (!this.session.check()) return;
    this.page = page;
    this.request?.unsubscribe();
    this.loading.set(true);
    this.error.set('');
    this.collection.set(null);
    this.rankings.set(null);
    const opts = { error: (err: unknown) => { this.error.set(achievementError(err)); this.loading.set(false); } };
    if (this.leaderboard) {
      this.request = this.api.leaderboard(page).pipe(this.session.guard(), takeUntilDestroyed(this.destroy))
        .subscribe({ ...opts, next: result => { this.rankings.set(result); this.loading.set(false); } });
    } else {
      this.request = this.api.myAwards(page).pipe(this.session.guard(), takeUntilDestroyed(this.destroy))
        .subscribe({ ...opts, next: result => { this.collection.set(result); this.loading.set(false); } });
    }
  }

  loadSummary(): void {
    if (!this.session.check()) return;
    this.summaryRequest?.unsubscribe();
    this.summaryError.set('');
    this.summaryRequest = this.api.summary().pipe(this.session.guard(), takeUntilDestroyed(this.destroy)).subscribe({
      next: result => this.summary.set(result),
      error: err => this.summaryError.set(achievementError(err)),
    });
  }
}
