import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AdminConversationPageResponse,
  EmployeeConversationResponse,
  MessageItemResponse,
  MessagePageResponse
} from '../models/messaging.model';

@Injectable({
  providedIn: 'root'
})
export class MessagingService {
  private readonly http = inject(HttpClient);
  private readonly employeeApiUrl = `${environment.apiBaseUrl}/messages`;
  private readonly adminApiUrl = `${environment.apiBaseUrl}/admin/conversations`;

  getMyConversation(): Observable<EmployeeConversationResponse> {
    return this.http.get<EmployeeConversationResponse>(
      `${this.employeeApiUrl}/my-conversation`
    );
  }

  getMyMessages(
    page = 1,
    pageSize = 50,
    afterUtc?: string | null,
    afterId?: string | null
  ): Observable<MessagePageResponse> {
    let params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    if (afterUtc) {
      params = params.set('afterUtc', afterUtc);
    }
    if (afterId) {
      params = params.set('afterId', afterId);
    }

    return this.http.get<MessagePageResponse>(
      `${this.employeeApiUrl}/my-conversation/messages`,
      { params }
    );
  }

  sendEmployeeMessage(
    content: string,
    file?: File | null
  ): Observable<MessageItemResponse> {
    if (file) {
      const formData = new FormData();
      if (content) {
        formData.append('content', content);
      }
      formData.append('file', file, file.name);
      return this.http.post<MessageItemResponse>(
        `${this.employeeApiUrl}/my-conversation/messages`,
        formData
      );
    }

    return this.http.post<MessageItemResponse>(
      `${this.employeeApiUrl}/my-conversation/messages`,
      { content }
    );
  }

  getAdminConversations(
    search = '',
    page = 1,
    pageSize = 20
  ): Observable<AdminConversationPageResponse> {
    let params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    const trimmed = search.trim();
    if (trimmed) {
      params = params.set('search', trimmed);
    }

    return this.http.get<AdminConversationPageResponse>(
      this.adminApiUrl,
      { params }
    );
  }

  getAdminConversationMessages(
    conversationId: string,
    page = 1,
    pageSize = 50,
    afterUtc?: string | null,
    afterId?: string | null
  ): Observable<MessagePageResponse> {
    let params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    if (afterUtc) {
      params = params.set('afterUtc', afterUtc);
    }
    if (afterId) {
      params = params.set('afterId', afterId);
    }

    return this.http.get<MessagePageResponse>(
      `${this.adminApiUrl}/${conversationId}/messages`,
      { params }
    );
  }

  sendAdminMessage(
    conversationId: string,
    content: string,
    file?: File | null
  ): Observable<MessageItemResponse> {
    if (file) {
      const formData = new FormData();
      if (content) {
        formData.append('content', content);
      }
      formData.append('file', file, file.name);
      return this.http.post<MessageItemResponse>(
        `${this.adminApiUrl}/${conversationId}/messages`,
        formData
      );
    }

    return this.http.post<MessageItemResponse>(
      `${this.adminApiUrl}/${conversationId}/messages`,
      { content }
    );
  }

  getAttachmentBlob(messageId: string, download = false): Observable<Blob> {
    let params = new HttpParams();
    if (download) {
      params = params.set('download', 'true');
    }

    return this.http.get(`${this.employeeApiUrl}/${messageId}/attachment`, {
      params,
      responseType: 'blob'
    });
  }
}

