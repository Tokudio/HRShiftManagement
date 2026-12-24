import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ApproveShiftChangePayload,
  ManagerShiftChangeRequestPage,
  ManagerShiftChangeStatus,
  ShiftChangeDecisionResponse
} from '../models/manager-shift-change-request.model';

@Injectable({
  providedIn: 'root'
})
export class ManagerShiftChangeRequestService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiBaseUrl}/manager/shift-change-requests`;

  getRequests(
    status: ManagerShiftChangeStatus | 'All' = 'All',
    employeeId?: string | null,
    page = 1,
    pageSize = 20
  ): Observable<ManagerShiftChangeRequestPage> {
    let params = new HttpParams()
      .set('status', status)
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    if (employeeId) {
      params = params.set('employeeId', employeeId);
    }

    return this.http.get<ManagerShiftChangeRequestPage>(this.apiUrl, { params });
  }

  approve(
    id: string,
    payload: ApproveShiftChangePayload = {}
  ): Observable<ShiftChangeDecisionResponse> {
    return this.http.post<ShiftChangeDecisionResponse>(
      `${this.apiUrl}/${id}/approve`,
      payload
    );
  }

  reject(id: string, reason: string): Observable<ShiftChangeDecisionResponse> {
    return this.http.post<ShiftChangeDecisionResponse>(
      `${this.apiUrl}/${id}/reject`,
      { reason }
    );
  }
}

