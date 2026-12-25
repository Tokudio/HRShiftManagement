import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

import {
  AttendanceEmployeeOption,
  AttendanceReasonRequest,
  ExcusedAbsenceRequest,
  ManagerAttendanceFilter,
  ManagerAttendanceResponse,
  ManagerAttendanceRow,
  ManualAttendanceAdjustRequest
} from '../models/manager-attendance.model';

@Injectable({
  providedIn: 'root'
})
export class ManagerAttendanceService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiBaseUrl}/manager/attendance`;

  getEmployees(): Observable<AttendanceEmployeeOption[]> {
    return this.http.get<AttendanceEmployeeOption[]>(`${this.apiUrl}/employees`);
  }

  getReport(filter: ManagerAttendanceFilter): Observable<ManagerAttendanceResponse> {
    let params = new HttpParams()
      .set('page', filter.page.toString())
      .set('pageSize', filter.pageSize.toString());

    if (filter.employeeId) {
      params = params.set('employeeId', filter.employeeId);
    }

    if (filter.fromDate) {
      params = params.set('fromDate', filter.fromDate);
    }

    if (filter.toDate) {
      params = params.set('toDate', filter.toDate);
    }

    if (filter.isLate !== undefined) {
      params = params.set('isLate', filter.isLate);
    }

    if (filter.status) {
      params = params.set('status', filter.status);
    }

    return this.http.get<ManagerAttendanceResponse>(this.apiUrl, { params });
  }

  manualAdjust(
    shiftAssignmentId: string,
    payload: ManualAttendanceAdjustRequest
  ): Observable<ManagerAttendanceRow> {
    return this.http.post<ManagerAttendanceRow>(
      `${this.apiUrl}/${encodeURIComponent(shiftAssignmentId)}/manual-adjust`,
      payload
    );
  }

  markExcusedAbsence(
    shiftAssignmentId: string,
    payload: ExcusedAbsenceRequest
  ): Observable<ManagerAttendanceRow> {
    return this.http.post<ManagerAttendanceRow>(
      `${this.apiUrl}/${encodeURIComponent(shiftAssignmentId)}/excused-absence`,
      payload
    );
  }

  markUnexcusedAbsence(
    shiftAssignmentId: string,
    payload: AttendanceReasonRequest
  ): Observable<ManagerAttendanceRow> {
    return this.http.post<ManagerAttendanceRow>(
      `${this.apiUrl}/${encodeURIComponent(shiftAssignmentId)}/unexcused-absence`,
      payload
    );
  }

  cancelShift(
    shiftAssignmentId: string,
    payload: AttendanceReasonRequest
  ): Observable<ManagerAttendanceRow> {
    return this.http.post<ManagerAttendanceRow>(
      `${this.apiUrl}/${encodeURIComponent(shiftAssignmentId)}/cancel-shift`,
      payload
    );
  }
}
