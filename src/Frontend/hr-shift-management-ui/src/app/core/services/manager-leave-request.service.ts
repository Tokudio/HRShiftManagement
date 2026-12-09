import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

import {
  ManagerLeaveRequestPage,
  LeaveDecisionResponse
} from '../models/manager-leave-request.model';

@Injectable({
  providedIn: 'root'
})
export class ManagerLeaveRequestService {

  private readonly http = inject(HttpClient);

  private readonly apiUrl =
    `${environment.apiBaseUrl}/manager/leave-requests`;

  // ==========================================
  // 1. LAY TAT CA DON NGHI PHEP
  // ==========================================

  // GET /api/manager/leave-requests
  //
  // Bao gom:
  // Pending  - Cho duyet
  // Approved - Da duyet
  // Rejected - Da tu choi

  getAll(
    page: number = 1,
    pageSize: number = 20
  ): Observable<ManagerLeaveRequestPage> {

    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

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
