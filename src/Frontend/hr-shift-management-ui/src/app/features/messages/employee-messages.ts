import { CommonModule } from '@angular/common';
import {
  Component,
  ElementRef,
  HostListener,
  OnDestroy,
  OnInit,
  ViewChild,
  inject,
  signal
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  MESSAGE_ATTACHMENT_ACCEPT,
  MessageItemResponse,
  formatAttachmentSize,
  getAttachmentBadgeLabel,
  isImageAttachmentFile,
  validateMessageAttachmentFile
} from '../../core/models/messaging.model';
import { MessagingService } from '../../core/services/messaging.service';

@Component({
  selector: 'app-employee-messages',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './employee-messages.html',
  styleUrl: './employee-messages.scss'
})
export class EmployeeMessages implements OnInit, OnDestroy {
  private readonly messagingService = inject(MessagingService);
  private pollTimer: ReturnType<typeof setInterval> | null = null;
  private isPollingInFlight = false;
  private destroyed = false;
  private readonly loadingImages = new Set<string>();
  private readonly createdObjectUrls = new Map<string, string>();

  @ViewChild('messageScrollContainer')
  private messageScrollContainer?: ElementRef<HTMLDivElement>;

  @ViewChild('fileInput')
  private fileInput?: ElementRef<HTMLInputElement>;

  readonly acceptedExtensions = MESSAGE_ATTACHMENT_ACCEPT;
  readonly messages = signal<MessageItemResponse[]>([]);
  readonly conversationId = signal<string | null>(null);
  readonly loading = signal(true);
  readonly sending = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly feedback = signal<{ type: 'success' | 'error'; text: string } | null>(null);
  readonly hasPreviousPage = signal(false);
  readonly currentPage = signal(1);
  readonly pageSize = 50;

  readonly selectedFile = signal<File | null>(null);
  readonly selectedPreviewUrl = signal<string | null>(null);
  readonly selectedIsImage = signal(false);
  readonly imageUrls = signal<Record<string, string>>({});
  readonly failedImages = signal<Record<string, boolean>>({});
  readonly downloadingId = signal<string | null>(null);
  readonly lightboxMessage = signal<MessageItemResponse | null>(null);

  draftContent = '';

  private readonly timeFormatter = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false
  });

  ngOnInit(): void {
    this.loadInitialMessages();
    this.startPolling();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.stopPolling();
    this.revokeSelectedPreview();
    this.revokeAllMessageImages();
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.lightboxMessage()) {
      this.closeLightbox();
    }
  }

  loadInitialMessages(): void {
    this.loading.set(true);
    this.loadError.set(null);

    this.messagingService.getMyMessages(1, this.pageSize).subscribe({
      next: (res) => {
        if (this.destroyed) return;
        this.conversationId.set(res.conversationId);
        this.messages.set(res.items);
        this.currentPage.set(res.page);
        this.hasPreviousPage.set(res.hasPreviousPage);
        this.loading.set(false);
        this.ensureImagePreviews(res.items);
        this.scrollToBottom();
      },
      error: () => {
        if (this.destroyed) return;
        this.loading.set(false);
        this.loadError.set('Không thể tải lịch sử tin nhắn. Vui lòng thử lại.');
      }
    });
  }

  refreshNow(): void {
    if (this.messages().length === 0) {
      this.loadInitialMessages();
      return;
    }
    this.pollNewMessages();
  }

  triggerFilePicker(): void {
    if (this.sending()) return;
    this.fileInput?.nativeElement.click();
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    input.value = '';

    if (!file) return;

    const validationError = validateMessageAttachmentFile(file);
    if (validationError) {
      this.feedback.set({ type: 'error', text: validationError });
      return;
    }

    this.revokeSelectedPreview();
    this.selectedFile.set(file);
    const isImage = isImageAttachmentFile(file);
    this.selectedIsImage.set(isImage);
    if (isImage) {
      this.selectedPreviewUrl.set(URL.createObjectURL(file));
    }
    this.feedback.set(null);
  }

  clearSelectedFile(): void {
    this.revokeSelectedPreview();
    this.selectedFile.set(null);
    this.selectedIsImage.set(false);
  }

  onKeyDown(event: KeyboardEvent): void {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      this.sendMessage();
    }
  }

  canSend(): boolean {
    return !this.sending() && (!!this.draftContent.trim() || !!this.selectedFile());
  }

  sendMessage(): void {
    if (this.sending()) return;

    const trimmed = this.draftContent.trim();
    const file = this.selectedFile();

    if (!trimmed && !file) {
      this.feedback.set({ type: 'error', text: 'Vui lòng nhập nội dung tin nhắn hoặc chọn tệp đính kèm.' });
      return;
    }
    if (trimmed.length > 5000) {
      this.feedback.set({ type: 'error', text: 'Tin nhắn không được vượt quá 5000 ký tự.' });
      return;
    }
    if (file) {
      const validationError = validateMessageAttachmentFile(file);
      if (validationError) {
        this.feedback.set({ type: 'error', text: validationError });
        return;
      }
    }

    this.sending.set(true);
    this.feedback.set(null);

    this.messagingService.sendEmployeeMessage(trimmed, file).subscribe({
      next: (created) => {
        if (this.destroyed) return;
        this.conversationId.set(created.conversationId);
        this.appendUniqueMessages([created]);
        this.draftContent = '';
        this.clearSelectedFile();
        this.sending.set(false);
        this.feedback.set({ type: 'success', text: 'Đã gửi tin nhắn thành công.' });
        this.scrollToBottom();
      },
      error: (err) => {
        if (this.destroyed) return;
        this.sending.set(false);
        const msg = err?.error?.message || 'Không thể gửi tin nhắn. Vui lòng kiểm tra kết nối và thử lại.';
        this.feedback.set({ type: 'error', text: msg });
      }
    });
  }

  openLightbox(msg: MessageItemResponse): void {
    if (!msg.attachment?.isImage || !this.imageUrls()[msg.id]) return;
    this.lightboxMessage.set(msg);
  }

  closeLightbox(): void {
    this.lightboxMessage.set(null);
  }

  retryImageLoad(msg: MessageItemResponse): void {
    if (!msg.attachment?.isImage) return;
    const nextFailed = { ...this.failedImages() };
    delete nextFailed[msg.id];
    this.failedImages.set(nextFailed);
    this.loadMessageImage(msg.id);
  }

  downloadAttachment(msg: MessageItemResponse): void {
    if (!msg.attachment || this.downloadingId() === msg.id) return;
    this.downloadingId.set(msg.id);

    this.messagingService.getAttachmentBlob(msg.id, true).subscribe({
      next: (blob) => {
        if (this.destroyed) return;
        this.downloadingId.set(null);
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = msg.attachment?.originalFileName || 'tep-dinh-kem';
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
      },
      error: (err) => {
        if (this.destroyed) return;
        this.downloadingId.set(null);
        const msgText = err?.error?.message || 'Không thể tải xuống tệp đính kèm. Vui lòng thử lại.';
        this.feedback.set({ type: 'error', text: msgText });
      }
    });
  }

  formatSize(bytes: number): string {
    return formatAttachmentSize(bytes);
  }

  fileBadge(fileName: string): string {
    return getAttachmentBadgeLabel(fileName);
  }

  formatTime(isoUtc: string): string {
    try {
      return this.timeFormatter.format(new Date(isoUtc));
    } catch {
      return isoUtc;
    }
  }

  private startPolling(): void {
    this.stopPolling();
    this.pollTimer = setInterval(() => {
      if (this.destroyed || this.loading() || this.sending()) return;
      this.pollNewMessages();
    }, 7000);
  }

  private stopPolling(): void {
    if (this.pollTimer !== null) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }

  private pollNewMessages(): void {
    if (this.isPollingInFlight) return;
    const current = this.messages();
    const last = current.length > 0 ? current[current.length - 1] : null;

    this.isPollingInFlight = true;
    this.messagingService
      .getMyMessages(1, this.pageSize, last?.sentAtUtc ?? null, last?.id ?? null)
      .subscribe({
        next: (res) => {
          this.isPollingInFlight = false;
          if (this.destroyed) return;
          if (res.conversationId) {
            this.conversationId.set(res.conversationId);
          }
          if (res.items.length > 0) {
            this.appendUniqueMessages(res.items);
            this.scrollToBottom();
          }
        },
        error: () => {
          this.isPollingInFlight = false;
        }
      });
  }

  private appendUniqueMessages(incoming: MessageItemResponse[]): void {
    const current = this.messages();
    const existingIds = new Set(current.map((m) => m.id));
    const toAdd = incoming.filter((m) => !existingIds.has(m.id));
    if (toAdd.length > 0) {
      this.messages.set([...current, ...toAdd]);
      this.ensureImagePreviews(toAdd);
    }
  }

  private ensureImagePreviews(items: MessageItemResponse[]): void {
    for (const item of items) {
      if (item.attachment?.isImage) {
        this.loadMessageImage(item.id);
      }
    }
  }

  private loadMessageImage(messageId: string): void {
    if (this.createdObjectUrls.has(messageId) || this.loadingImages.has(messageId)) {
      return;
    }

    this.loadingImages.add(messageId);
    this.messagingService.getAttachmentBlob(messageId, false).subscribe({
      next: (blob) => {
        this.loadingImages.delete(messageId);
        if (this.destroyed) return;
        const objectUrl = URL.createObjectURL(blob);
        this.createdObjectUrls.set(messageId, objectUrl);
        this.imageUrls.set({ ...this.imageUrls(), [messageId]: objectUrl });
      },
      error: () => {
        this.loadingImages.delete(messageId);
        if (this.destroyed) return;
        this.failedImages.set({ ...this.failedImages(), [messageId]: true });
      }
    });
  }

  private revokeSelectedPreview(): void {
    const preview = this.selectedPreviewUrl();
    if (preview) {
      URL.revokeObjectURL(preview);
      this.selectedPreviewUrl.set(null);
    }
  }

  private revokeAllMessageImages(): void {
    for (const url of this.createdObjectUrls.values()) {
      URL.revokeObjectURL(url);
    }
    this.createdObjectUrls.clear();
  }

  private scrollToBottom(): void {
    setTimeout(() => {
      const el = this.messageScrollContainer?.nativeElement;
      if (el) {
        el.scrollTop = el.scrollHeight;
      }
    }, 0);
  }
}

