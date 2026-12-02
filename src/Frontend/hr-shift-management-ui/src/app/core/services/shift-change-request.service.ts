import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';
import {
  CreateShiftChangeRequest, ShiftChangeRequest, ShiftChangeRequestPage,
} from '../models/shift-change-request.model';

@Injectable({ providedIn: 'root' })
export class ShiftChangeRequestService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/shift-change-requests`;

  create({ shiftAssignmentId, reason }: CreateShiftChangeRequest) {
    return this.http.post<ShiftChangeRequest>(this.url, { shiftAssignmentId, reason }, { observe: 'response' });
  }

  getMyRequests(page = 1, pageSize = 20) {
    return this.http.get<ShiftChangeRequestPage>(`${this.url}/me`, { params: { page, pageSize } });
  }
}
