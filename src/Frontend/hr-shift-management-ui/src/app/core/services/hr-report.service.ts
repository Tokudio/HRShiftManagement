import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

import {
  HrReportFilter,
  HrReportResponse
} from '../models/hr-report.model';

// US 6.1 - Xem bao cao nhan su

@Injectable({
  providedIn: 'root'
})
export class HrReportService {

  private readonly http = inject(HttpClient);

  // Dia chi API Backend
  private readonly apiUrl =
    `${environment.apiBaseUrl}/manager/reports`;

  // ==========================================
  // 1. LAY BAO CAO NHAN SU
  // ==========================================

  getReport(
    filter: HrReportFilter
  ): Observable<HrReportResponse> {

    // Thiet lap khoang thoi gian
    let params = new HttpParams()
      .set('fromDate', filter.fromDate)
      .set('toDate', filter.toDate);

    // Loc theo phong ban
    const department = filter.department?.trim();

    if (department) {
      params = params.set('department', department);
    }

    // Goi API lay du lieu bao cao
    return this.http.get<HrReportResponse>(
      this.apiUrl,
      { params }
    );
  }
}