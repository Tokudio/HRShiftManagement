import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

import {
  AttendanceEmployeeOption,
  ManagerAttendanceFilter,
  ManagerAttendanceResponse
} from '../models/manager-attendance.model';

// US 3.3 - Theo doi du lieu cham cong cua nhan vien

@Injectable({
  providedIn: 'root'
})
export class ManagerAttendanceService {

  private readonly http = inject(HttpClient);

  // API Backend
  private readonly apiUrl =
    `${environment.apiBaseUrl}/manager/attendance`;

  // ==========================================
  // 1. LAY DANH SACH NHAN VIEN
  // ==========================================

  getEmployees(): Observable<AttendanceEmployeeOption[]> {

    return this.http.get<AttendanceEmployeeOption[]>(
      `${this.apiUrl}/employees`
    );
  }

  // ==========================================
  // 2. LAY DANH SACH CHAM CONG
  // ==========================================

  getReport(
    filter: ManagerAttendanceFilter
  ): Observable<ManagerAttendanceResponse> {

    let params = new HttpParams()
      .set('page', filter.page.toString())
      .set('pageSize', filter.pageSize.toString());

    // Loc theo nhan vien
    if (filter.employeeId) {
      params = params.set(
        'employeeId',
        filter.employeeId
      );
    }

    // Loc theo ngay bat dau
    if (filter.fromDate) {
      params = params.set(
        'fromDate',
        filter.fromDate
      );
    }

    // Loc theo ngay ket thuc
    if (filter.toDate) {
      params = params.set(
        'toDate',
        filter.toDate
      );
    }

    if (filter.isLate !== undefined) {
      params = params.set('isLate', filter.isLate);
    }

    return this.http.get<ManagerAttendanceResponse>(
      this.apiUrl,
      { params }
    );
  }
}
