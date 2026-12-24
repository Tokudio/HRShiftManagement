import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

import {
  ManagerLeaveRequestPage,
  LeaveDecisionResponse
} from '../models/manager-leave-request.model';

// US 4.2 - Duyet hoac tu choi don nghi phep
// US 6.3 - Xem bao cao cham cong va nghi phep

@Injectable({
  providedIn: 'root'
})
export class ManagerLeaveRequestService {

  private readonly http = inject(HttpClient);

  private readonly apiUrl =
    `${environment.apiBaseUrl}/manager/leave-requests`;

  // ==========================================
  // 1. LAY DANH SACH DON NGHI PHEP
  // US 4.2 VA US 6.3
  // ==========================================

  getAll(
    page: number = 1,
    pageSize: number = 20,
    employeeId?: string,
    fromDate?: string,
    toDate?: string
  ): Observable<ManagerLeaveRequestPage> {

    // Thiet lap phan trang
    let params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    // Loc theo nhan vien
    if (employeeId?.trim()) {

      params = params.set(
        'employeeId',
        employeeId.trim()
      );
    }

    // Loc theo ngay bat dau
    if (fromDate) {

      params = params.set(
        'fromDate',
        fromDate
      );
    }

    // Loc theo ngay ket thuc
    if (toDate) {

      params = params.set(
        'toDate',
        toDate
      );
    }

    // Goi API lay danh sach don nghi phep
    return this.http.get<ManagerLeaveRequestPage>(
      this.apiUrl,
      { params }
    );
  }

  // ==========================================
  // 2. LAY CAC DON CHO DUYET
  // ==========================================

  getPending(
    page: number = 1,
    pageSize: number = 20
  ): Observable<ManagerLeaveRequestPage> {

    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    return this.http.get<ManagerLeaveRequestPage>(
      `${this.apiUrl}/pending`,
      { params }
    );
  }

  // ==========================================
  // 3. PHE DUYET DON NGHI PHEP
  // ==========================================

  approve(
    requestId: string
  ): Observable<LeaveDecisionResponse> {

    return this.http.post<LeaveDecisionResponse>(
      `${this.apiUrl}/${encodeURIComponent(requestId)}/approve`,
      {}
    );
  }

  // ==========================================
  // 4. TU CHOI DON NGHI PHEP
  // ==========================================

  reject(
    requestId: string,
    reason: string
  ): Observable<LeaveDecisionResponse> {

    return this.http.post<LeaveDecisionResponse>(
      `${this.apiUrl}/${encodeURIComponent(requestId)}/reject`,
      {
        reason: reason.trim()
      }
    );
  }
}