import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

import {
  PerformanceEmployeeOption,
  ManagerPerformanceFilter,
  ManagerPerformanceResponse
} from '../models/manager-performance.model';

// US 5.3 - Theo doi hieu suat nhan vien

@Injectable({
  providedIn: 'root'
})
export class ManagerPerformanceService {

  private readonly http = inject(HttpClient);

  // Dia chi API Backend
  private readonly apiUrl =
    `${environment.apiBaseUrl}/manager/performance`;

  // ==========================================
  // 1. LAY DANH SACH NHAN VIEN
  // ==========================================

  getEmployees(): Observable<PerformanceEmployeeOption[]> {

    return this.http.get<PerformanceEmployeeOption[]>(
      `${this.apiUrl}/employees`
    );
  }

  // ==========================================
  // 2. LAY BAO CAO HIEU SUAT NHAN VIEN
  // ==========================================

  getReport(
    filter: ManagerPerformanceFilter
  ): Observable<ManagerPerformanceResponse> {

    // Thiet lap tham so loc va phan trang
    let params = new HttpParams()
      .set('fromDate', filter.fromDate)
      .set('toDate', filter.toDate)
      .set('page', filter.page.toString())
      .set('pageSize', filter.pageSize.toString());

    // Loc theo nhan vien
    const employeeId = filter.employeeId?.trim();

    if (employeeId) {
      params = params.set('employeeId', employeeId);
    }

    // Goi API lay du lieu
    return this.http.get<ManagerPerformanceResponse>(
      this.apiUrl,
      { params }
    );
  }
}