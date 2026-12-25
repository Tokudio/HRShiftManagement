import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { catchError, map, throwError, timeout } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ConfirmRequest, CreateRate, DateRange, HistoryPage, PayrollDetail, PayrollSummary, Preview, RateHistory, RatePage, RateRecord,
} from './payroll.models';

const moneyFields = new Set(['hourlyRate', 'estimatedGrossSalary', 'totalEstimatedGrossSalary',
  'appliedHourlyRate', 'estimatedAmount', 'totalAmount', 'totalSalary']);

function payrollJson<T>(body: string): T {
  // Quét token chuỗi nguyên vẹn để giữ decimal trước khi JSON.parse làm tròn số lớn.
  const tokens = /"(?:[^"\\]|\\.)*"(?:\s*:\s*(-?\d+(?:\.\d+)?)(?=\s*[,}]))?/g;
  const exact = body.replace(tokens, (token, decimal: string | undefined) => {
    if (decimal === undefined) return token;
    const colon = token.lastIndexOf(':');
    const field = JSON.parse(token.slice(0, colon)) as string;
    return moneyFields.has(field) ? token.slice(0, token.length - decimal.length) + JSON.stringify(decimal) : token;
  });
  return JSON.parse(exact) as T;
}

@Injectable({ providedIn: 'root' })
export class PayrollApi {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiBaseUrl;
  private readonly payroll = this.base + '/payroll';
  private readonly salary = this.base + '/salary-rates';

  rates(search: string, page: number) {
    return this.get<RatePage>(this.salary, { search, page, pageSize: 20 });
  }
  rateHistory(userId: string) {
    return this.get<RateHistory>(`${this.salary}/${encodeURIComponent(userId)}`);
  }
  createRate(body: CreateRate) {
    return this.write<RateRecord>('POST', this.salary, body);
  }
  updateRate(id: string, hourlyRate: number) {
    return this.write<RateRecord>('PUT', `${this.salary}/${encodeURIComponent(id)}`, { hourlyRate });
  }
  preview(range: DateRange) {
    return this.get<Preview>(this.payroll + '/preview', { fromDate: range.fromDate, toDate: range.toDate });
  }
  confirm(request: ConfirmRequest) {
    const { fromDate, toDate, previewHash } = request;
    return this.write<PayrollSummary>('POST', this.payroll + '/confirm', { fromDate, toDate, previewHash });
  }
  history(page = 1, range?: Partial<DateRange>) {
    const params: Record<string, string | number> = { page, pageSize: 20 };
    if (range?.fromDate) params['fromDate'] = range.fromDate;
    if (range?.toDate) params['toDate'] = range.toDate;
    return this.get<HistoryPage>(this.payroll, params);
  }
  detail(id: string) {
    return this.get<PayrollDetail>(`${this.payroll}/${encodeURIComponent(id)}`);
  }
  private get<T>(url: string, params?: Record<string, string | number>) {
    return this.http.get(url, { params, responseType: 'text', cache: 'no-store' })
      .pipe(map(body => payrollJson<T>(body)));
  }
  private write<T>(method: 'POST' | 'PUT', url: string, body: object) {
    return this.http.request(method, url, { body, responseType: 'text' }).pipe(
      timeout(20_000), map(response => payrollJson<T>(response)),
      catchError((failure: unknown) => {
        if (failure instanceof HttpErrorResponse && typeof failure.error === 'string') {
          let error: unknown;
          try { error = JSON.parse(failure.error); } catch { error = null; }
          return throwError(() => new HttpErrorResponse({
            error, status: failure.status, statusText: failure.statusText, headers: failure.headers, url: failure.url ?? undefined,
          }));
        }
        return throwError(() => failure);
      }),
    );
  }
}
