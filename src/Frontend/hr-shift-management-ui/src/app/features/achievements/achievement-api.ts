import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { timeout } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface BadgeInput { name: string; description: string; imagePath: string; rewardPoints: number; isActive: boolean; }
export interface Badge extends BadgeInput { id: string; awardCount: number; }
export interface EmployeeOption { id: string; fullName: string; }
export interface Award {
  id: string; badgeId: string; name: string; description: string; imagePath: string;
  awardedPoints: number; awardedAtUtc: string;
}
export interface AdminAward { id: string; userId: string; fullName: string; badgeName: string; awardedPoints: number; awardedAtUtc: string; }
export interface Summary { totalPoints: number; badgeCount: number; rank: number | null; latestBadge: Award | null; }
export interface Leader { rank: number; fullName: string; totalPoints: number; badgeCount: number; isCurrentUser: boolean; }
export interface Page<T> { items: T[]; page: number; hasMore: boolean; }

const root = environment.apiBaseUrl;
const badges = root + '/badges';
const achievements = root + '/achievements';
const badgeImages = root + '/badge-images';

@Injectable({ providedIn: 'root' })
export class AchievementApi {
  private readonly http = inject(HttpClient);
  badges(page: number) { return this.getPage<Badge>(badges, page, 12); }
  employees(search: string, page: number) { return this.getPage<EmployeeOption>(badges + '/eligible-employees', page, 12, { search }); }
  awards(id: string, page: number) { return this.getPage<AdminAward>(badges + '/' + id + '/awards', page, 10); }
  save(badge: BadgeInput, id?: string) {
    return (id ? this.http.put<Badge>(badges + '/' + id, badge) : this.http.post<Badge>(badges, badge)).pipe(timeout(20_000));
  }
  remove(id: string) { return this.http.delete<{ archived: boolean }>(badges + '/' + id).pipe(timeout(20_000)); }
  award(id: string, userId: string) { return this.http.post<Award>(badges + '/' + id + '/award', { userId }).pipe(timeout(20_000)); }
  upload(file: File) {
    const body = new FormData();
    body.append('file', file);
    return this.http.post<{ imagePath: string }>(badgeImages, body).pipe(timeout(30_000));
  }
  myAwards(page: number) { return this.getPage<Award>(achievements + '/me', page, 12); }
  summary() { return this.http.get<Summary>(achievements + '/me/summary'); }
  leaderboard(page: number) { return this.getPage<Leader>(achievements + '/leaderboard', page, 20); }

  private getPage<T>(url: string, page: number, pageSize: number, filters: Record<string, string> = {}) {
    return this.http.get<Page<T>>(url, { params: { page, pageSize, ...filters } });
  }
}

export const imageUrl = (path: string) => badgeImages + '/' + encodeURIComponent(path);
const number = new Intl.NumberFormat('vi-VN');
export const points = (value: number) => number.format(value);
const date = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'medium' });
export const localDay = (value: string) => date.format(new Date(value));

export function achievementError(error: unknown, fallback = 'Không tải được dữ liệu. Hãy thử lại.'): string {
  if (!(error instanceof HttpErrorResponse)) return fallback;
  switch (error.error?.code) {
    case 'DuplicateAward': return 'Nhân viên đã nhận huy hiệu này.';
    case 'InactiveBadge': return 'Huy hiệu đã ngừng hoạt động.';
    case 'InvalidEmployee': return 'Hãy chọn nhân viên đang hoạt động.';
    case 'InvalidBadge': return 'Hãy kiểm tra tên, mô tả, ảnh và điểm thưởng.';
    case 'InvalidBadgeImage':
    case 'BadgeImageTooLarge': return 'Chọn ảnh JPG, PNG hoặc WebP hợp lệ, tối đa 2 MiB.';
  }
  if (error.status === 401) return 'Phiên đã hết hạn. Vui lòng đăng nhập lại.';
  if (error.status === 403) return 'Bạn không có quyền thực hiện thao tác này.';
  if (error.status === 404) return 'Dữ liệu không còn tồn tại. Hãy tải lại.';
  if (error.status === 413) return 'Tệp tải lên vượt quá 2 MiB.';
  return fallback;
}
