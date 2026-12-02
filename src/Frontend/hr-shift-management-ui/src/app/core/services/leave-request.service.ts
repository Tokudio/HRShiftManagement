import { HttpClient, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CreateLeaveRequest, LeaveRequest, LeaveRequestPage } from '../models/leave-request.model';

@Injectable({ providedIn: 'root' })
export class LeaveRequestService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/leave-requests`;

  create({ startTime, endTime, reason }: CreateLeaveRequest): Observable<HttpResponse<LeaveRequest>> {
    return this.http.post<LeaveRequest>(this.url, { startTime, endTime, reason }, { observe: 'response' });
  }

  getMyRequests(page: number, pageSize: number): Observable<LeaveRequestPage> {
    return this.http.get<LeaveRequestPage>(`${this.url}/me`, { params: { page, pageSize } });
  }
}
