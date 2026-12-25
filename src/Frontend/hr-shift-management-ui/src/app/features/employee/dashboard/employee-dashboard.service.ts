import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { EmployeeDashboardResponse } from './employee-dashboard.model';

@Injectable({ providedIn: 'root' })
export class EmployeeDashboardService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiBaseUrl}/employee/dashboard`;

  getDashboard(): Observable<EmployeeDashboardResponse> {
    return this.http.get<EmployeeDashboardResponse>(this.apiUrl);
  }
}

