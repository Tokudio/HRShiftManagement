import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AttendanceHistory, AttendanceRecord, CurrentAttendance } from '../models/attendance.model';

@Injectable({ providedIn: 'root' })
export class AttendanceService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/attendance`;

  getCurrent(): Observable<CurrentAttendance> {
    return this.http.get<CurrentAttendance>(`${this.url}/me`);
  }

  getHistory(page: number, pageSize: number): Observable<AttendanceHistory> {
    return this.http.get<AttendanceHistory>(`${this.url}/me/history`, { params: { page, pageSize } });
  }

  checkIn(shiftAssignmentId: string): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>(`${this.url}/check-in`, { shiftAssignmentId });
  }

  checkOut(shiftAssignmentId: string): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>(`${this.url}/check-out`, { shiftAssignmentId });
  }
}
