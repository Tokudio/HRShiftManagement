import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

// ==========================================
// 1. THONG TIN BAI DANG
// ==========================================

export interface InternalPost {
  id: string;
  title: string;
  content: string;
  imageUrl: string | null;

  authorId: string;
  authorName: string;

  createdAt: string;
  updatedAt: string | null;

  likeCount: number;
  isLiked: boolean;
}

// ==========================================
// 2. DU LIEU TAO / SUA BAI DANG
// ==========================================

export interface InternalPostRequest {
  title: string;
  content: string;

  // Anh dinh kem (khong bat buoc)
  image?: File | null;

  // Chi dung khi chinh sua
  removeImage?: boolean;
}

// ==========================================
// 3. SERVICE BANG TIN NOI BO
// ==========================================

@Injectable({
  providedIn: 'root'
})
export class InternalPostService {

  private readonly http = inject(HttpClient);

  private readonly apiUrl =
    `${environment.apiBaseUrl}/internal-posts`;

  // ==========================================
  // 4. LAY DANH SACH BAI DANG
  // ==========================================

  getAll(
    page: number = 1,
    pageSize: number = 20
  ): Observable<InternalPost[]> {

    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    return this.http.get<InternalPost[]>(
      this.apiUrl,
      { params }
    );
  }

  // ==========================================
  // 5. XEM CHI TIET BAI DANG
  // ==========================================

  getById(id: string): Observable<InternalPost> {
    return this.http.get<InternalPost>(
      `${this.apiUrl}/${encodeURIComponent(id)}`
    );
  }

  // ==========================================
  // 6. TAO BAI DANG
  // Manager / Admin
  // ==========================================

  create(
    data: InternalPostRequest
  ): Observable<InternalPost> {

    const formData = new FormData();

    formData.append('Title', data.title);
    formData.append('Content', data.content);

    if (data.image) {
      formData.append('image', data.image);
    }

    return this.http.post<InternalPost>(
      this.apiUrl,
      formData
    );
  }

  // ==========================================
  // 7. CHINH SUA BAI DANG
  // Manager / Admin
  // ==========================================

  update(
    id: string,
    data: InternalPostRequest
  ): Observable<InternalPost> {

    const formData = new FormData();

    formData.append('Title', data.title);
    formData.append('Content', data.content);

    if (data.image) {
      formData.append('image', data.image);
    }

    formData.append(
      'removeImage',
      String(data.removeImage ?? false)
    );

    return this.http.put<InternalPost>(
      `${this.apiUrl}/${encodeURIComponent(id)}`,
      formData
    );
  }

  // ==========================================
  // 8. XOA BAI DANG
  // Manager / Admin
  // ==========================================

  delete(id: string): Observable<void> {
    return this.http.delete<void>(
      `${this.apiUrl}/${encodeURIComponent(id)}`
    );
  }

  // ==========================================
  // 9. THICH BAI DANG
  // ==========================================

  like(id: string): Observable<InternalPost> {
    return this.http.put<InternalPost>(
      `${this.apiUrl}/${encodeURIComponent(id)}/like`,
      {}
    );
  }

  // ==========================================
  // 10. BO THICH BAI DANG
  // ==========================================

  unlike(id: string): Observable<InternalPost> {
    return this.http.delete<InternalPost>(
      `${this.apiUrl}/${encodeURIComponent(id)}/like`
    );
  }

  // ==========================================
  // 11. LAY DUONG DAN HINH ANH DAY DU
  // ==========================================

  getImageUrl(
    imagePath: string | null
  ): string | null {

    if (!imagePath) {
      return null;
    }

    // API: https://localhost:7075/api
    // Anh: https://localhost:7075/uploads/...
    const baseUrl = environment.apiBaseUrl
      .replace(/\/api\/?$/, '');

    const path = imagePath.startsWith('/')
      ? imagePath
      : `/${imagePath}`;

    return `${baseUrl}${path}`;
  }
}
