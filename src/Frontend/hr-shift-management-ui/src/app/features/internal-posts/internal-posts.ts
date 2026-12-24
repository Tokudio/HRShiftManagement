import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  OnInit,
  inject,
  signal
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';

import {
  InternalPost,
  InternalPostRequest,
  InternalPostService
} from '../../core/services/internal-post.service';

@Component({
  selector: 'app-internal-posts',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './internal-posts.html',
  styleUrl: './internal-posts.scss'
})
export class InternalPosts implements OnInit {

  private readonly service = inject(InternalPostService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly user = this.getCurrentUser();

  readonly currentUserId = this.user.id;
  readonly role = this.user.role;

  readonly canManage =
    this.role === 'manager' || this.role === 'admin';

  // ==========================================
  // 1. DANH SACH BAI DANG
  // ==========================================

  readonly posts = signal<InternalPost[]>([]);
  readonly selectedPost = signal<InternalPost | null>(null);

  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly errorMessage = signal('');
  readonly successMessage = signal('');

  readonly page = signal(1);
  readonly hasMore = signal(false);
  readonly pageSize = 20;

  // ==========================================
  // 2. FORM TAO / CHINH SUA
  // ==========================================

  readonly formOpen = signal(false);
  readonly editingPostId = signal<string | null>(null);

  title = '';
  content = '';
  selectedImage: File | null = null;
  removeImage = false;

  readonly pendingDelete = signal<InternalPost | null>(null);

  readonly likingPostIds = signal<ReadonlySet<string>>(
    new Set<string>()
  );

  ngOnInit(): void {
    this.loadPosts();
  }

  // ==========================================
  // 3. LAY THONG TIN NGUOI DUNG
  // ==========================================

  private getCurrentUser(): { id: string; role: string } {
    try {
      const stored = localStorage.getItem('user');

      if (!stored) {
        return { id: '', role: '' };
      }

      const user = JSON.parse(stored);

      return {
        id: String(user.id ?? ''),
        role: String(user.role ?? '').toLowerCase()
      };
    } catch {
      return { id: '', role: '' };
    }
  }

  // ==========================================
  // 4. KIEM TRA QUYEN SUA / XOA
  // ==========================================

  canEdit(post: InternalPost): boolean {
    if (this.role === 'admin') {
      return true;
    }

    return this.role === 'manager' &&
      post.authorId === this.currentUserId;
  }

  // ==========================================
  // 5. TAI DANH SACH BAI DANG
  // ==========================================

  loadPosts(page: number = 1): void {
    if (this.loading() || page < 1) {
      return;
    }

    this.loading.set(true);
    this.errorMessage.set('');

    this.service.getAll(page, this.pageSize)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false))
      )
      .subscribe({
        next: posts => {
          this.posts.set(posts);
          this.page.set(page);
          this.hasMore.set(posts.length === this.pageSize);
        },
        error: error => {
          this.errorMessage.set(
            this.getErrorMessage(
              error,
              'Không thể tải danh sách bài đăng.'
            )
          );
        }
      });
  }

  nextPage(): void {
    if (this.hasMore()) {
      this.loadPosts(this.page() + 1);
    }
  }

  previousPage(): void {
    if (this.page() > 1) {
      this.loadPosts(this.page() - 1);
    }
  }

  // ==========================================
  // 6. XEM CHI TIET
  // ==========================================

  viewPost(post: InternalPost): void {
    this.errorMessage.set('');

    this.service.getById(post.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => this.selectedPost.set(result),
        error: error => this.errorMessage.set(
          this.getErrorMessage(
            error,
            'Không thể xem chi tiết bài đăng.'
          )
        )
      });
  }

  closeDetail(): void {
    this.selectedPost.set(null);
  }

  // ==========================================
  // 7. MO FORM TAO BAI DANG
  // ==========================================

  openCreate(): void {
    if (!this.canManage) {
      return;
    }

    this.resetForm();
    this.formOpen.set(true);
  }

  // ==========================================
  // 8. MO FORM CHINH SUA
  // ==========================================

  openEdit(post: InternalPost): void {
    if (!this.canEdit(post)) {
      return;
    }

    this.resetForm();

    this.editingPostId.set(post.id);
    this.title = post.title;
    this.content = post.content;

    this.formOpen.set(true);
  }

  closeForm(): void {
    if (!this.saving()) {
      this.formOpen.set(false);
      this.resetForm();
    }
  }

  private resetForm(): void {
    this.editingPostId.set(null);
    this.title = '';
    this.content = '';
    this.selectedImage = null;
    this.removeImage = false;
    this.errorMessage.set('');
  }

  // ==========================================
  // 9. CHON HINH ANH
  // ==========================================

  onImageSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];

    if (!file) {
      return;
    }

    const acceptedTypes = [
      'image/jpeg',
      'image/png',
      'image/webp'
    ];

    if (
      !acceptedTypes.includes(file.type) ||
      file.size > 5 * 1024 * 1024
    ) {
      this.errorMessage.set(
        'Chỉ chọn ảnh JPG, PNG hoặc WEBP, tối đa 5MB.'
      );

      input.value = '';
      return;
    }

    this.selectedImage = file;
    this.removeImage = false;
    this.errorMessage.set('');
  }

  clearImage(): void {
    this.selectedImage = null;
    this.removeImage = true;
  }

  // ==========================================
  // 10. LUU BAI DANG
  // ==========================================

  savePost(): void {
    if (!this.canManage || this.saving()) {
      return;
    }

    const title = this.title.trim();
    const content = this.content.trim();

    if (
      !title ||
      !content ||
      title.length > 200 ||
      content.length > 10000
    ) {
      this.errorMessage.set(
        'Vui lòng nhập tiêu đề và nội dung hợp lệ.'
      );
      return;
    }

    const data: InternalPostRequest = {
      title,
      content,
      image: this.selectedImage,
      removeImage: this.removeImage
    };

    const editingId = this.editingPostId();

    const request = editingId
      ? this.service.update(editingId, data)
      : this.service.create(data);

    this.saving.set(true);
    this.errorMessage.set('');

    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.saving.set(false))
    ).subscribe({
      next: () => {
        this.formOpen.set(false);
        this.resetForm();

        this.successMessage.set(
          editingId
            ? 'Cập nhật bài đăng thành công.'
            : 'Đăng bài thành công.'
        );

        this.closeDetail();
        this.loadPosts(1);
      },
      error: error => {
        this.errorMessage.set(
          this.getErrorMessage(
            error,
            'Không thể lưu bài đăng.'
          )
        );
      }
    });
  }

  // ==========================================
  // 11. XOA BAI DANG
  // ==========================================

  requestDelete(post: InternalPost): void {
    if (this.canEdit(post)) {
      this.pendingDelete.set(post);
    }
  }

  cancelDelete(): void {
    if (!this.saving()) {
      this.pendingDelete.set(null);
    }
  }

  confirmDelete(): void {
    const post = this.pendingDelete();

    if (!post || !this.canEdit(post) || this.saving()) {
      return;
    }

    this.saving.set(true);
    this.errorMessage.set('');

    this.service.delete(post.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false))
      )
      .subscribe({
        next: () => {
          this.pendingDelete.set(null);
          this.closeDetail();

          this.successMessage.set(
            'Đã xóa bài đăng thành công.'
          );

          this.loadPosts(this.page());
        },
        error: error => {
          this.errorMessage.set(
            this.getErrorMessage(
              error,
              'Không thể xóa bài đăng.'
            )
          );
        }
      });
  }

  // ==========================================
  // 12. THICH / BO THICH
  // ==========================================

  toggleLike(post: InternalPost): void {
    if (this.likingPostIds().has(post.id)) {
      return;
    }

    this.likingPostIds.update(ids =>
      new Set([...ids, post.id])
    );

    const request = post.isLiked
      ? this.service.unlike(post.id)
      : this.service.like(post.id);

    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => {
        this.likingPostIds.update(ids => {
          const next = new Set(ids);
          next.delete(post.id);
          return next;
        });
      })
    ).subscribe({
      next: updated => {
        this.posts.update(posts =>
          posts.map(p =>
            p.id === updated.id ? updated : p
          )
        );

        if (this.selectedPost()?.id === updated.id) {
          this.selectedPost.set(updated);
        }
      },
      error: error => {
        this.errorMessage.set(
          this.getErrorMessage(
            error,
            'Không thể cập nhật lượt thích.'
          )
        );
      }
    });
  }

  // ==========================================
  // 13. HIEN THI HINH ANH
  // ==========================================

  getImageUrl(path: string | null): string | null {
    return this.service.getImageUrl(path);
  }

  // ==========================================
  // 14. XU LY THONG BAO LOI
  // ==========================================

  private getErrorMessage(
    error: unknown,
    fallback: string
  ): string {
    if (error instanceof HttpErrorResponse) {
      const message = error.error?.message;

      if (typeof message === 'string' && message.trim()) {
        return message;
      }
    }

    return fallback;
  }
}
