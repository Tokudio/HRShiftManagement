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
  AdminConversationListItemResponse,
  MESSAGE_ATTACHMENT_ACCEPT,
  MessageItemResponse,
  formatAttachmentSize,
  getAttachmentBadgeLabel,
  isImageAttachmentFile,
  validateMessageAttachmentFile
} from '../../core/models/messaging.model';
import { MessagingService } from '../../core/services/messaging.service';

@Component({
  selector: 'app-admin-messages',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './admin-messages.html',
  styleUrl: './admin-messages.scss'
})
export class AdminMessages implements OnInit, OnDestroy {
  private readonly messagingService = inject(MessagingService);
  private pollTimer: ReturnType<typeof setInterval> | null = null;
  private isPollingMessages = false;
  private isPollingList = false;
  private destroyed = false;
  private readonly loadingImages = new Set<string>();
  private readonly createdObjectUrls = new Map<string, string>();

  @ViewChild('adminMessageScroll')
  private adminMessageScroll?: ElementRef<HTMLDivElement>;

  @ViewChild('fileInput')
  private fileInput?: ElementRef<HTMLInputElement>;

  readonly acceptedExtensions = MESSAGE_ATTACHMENT_ACCEPT;
  readonly conversations = signal<AdminConversationListItemResponse[]>([]);
  readonly selectedConversation = signal<AdminConversationListItemResponse | null>(null);
  readonly messages = signal<MessageItemResponse[]>([]);

  readonly loadingList = signal(true);
  readonly listError = signal<string | null>(null);
  readonly listPage = signal(1);
  readonly listHasNext = signal(false);
  readonly listTotal = signal(0);

  readonly loadingMessages = signal(false);
  readonly messagesError = signal<string | null>(null);
  readonly sending = signal(false);
  readonly feedback = signal<{ type: 'success' | 'error'; text: string } | null>(null);

  readonly selectedFile = signal<File | null>(null);
  readonly selectedPreviewUrl = signal<string | null>(null);
  readonly selectedIsImage = signal(false);
  readonly imageUrls = signal<Record<string, string>>({});
  readonly failedImages = signal<Record<string, boolean>>({});
  readonly downloadingId = signal<string | null>(null);
  readonly lightboxMessage = signal<MessageItemResponse | null>(null);

  searchQuery = '';
  replyDraft = '';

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
    this.loadConversations(1);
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

  loadConversations(page = 1, silent = false): void {
    if (!silent) {
      this.loadingList.set(true);
      this.listError.set(null);
    }

    this.messagingService.getAdminConversations(this.searchQuery, page, 20).subscribe({
      next: (res) => {
        if (this.destroyed) return;
        this.conversations.set(res.items);
        this.listPage.set(res.page);
        this.listHasNext.set(res.hasNextPage);
        this.listTotal.set(res.totalCount);
        this.loadingList.set(false);
        this.isPollingList = false;

        const currentSelected = this.selectedConversation();
        if (currentSelected) {
          const updated = res.items.find(
            (c) => c.conversationId === currentSelected.conversationId
          );
          if (updated) {
            this.selectedConversation.set(updated);
          }
        }
      },
      error: () => {
        if (this.destroyed) return;
        this.isPollingList = false;
        if (!silent) {
          this.loadingList.set(false);
          this.listError.set('Không thể tải danh sách hội thoại. Vui lòng thử lại.');
        }
      }
    });
  }

  onSearch(): void {
    this.loadConversations(1);
  }

  selectConversation(conv: AdminConversationListItemResponse): void {
    this.selectedConversation.set(conv);
    this.feedback.set(null);
    this.replyDraft = '';
    this.clearSelectedFile();
    this.closeLightbox();
    this.loadMessagesForSelected(conv.conversationId);
  }

  loadMessagesForSelected(conversationId: string): void {
    this.loadingMessages.set(true);
    this.messagesError.set(null);

    this.messagingService.getAdminConversationMessages(conversationId, 1, 50).subscribe({
      next: (res) => {
        if (this.destroyed) return;
        if (this.selectedConversation()?.conversationId !== conversationId) return;
        this.messages.set(res.items);
        this.loadingMessages.set(false);
        this.ensureImagePreviews(res.items);
        this.scrollToBottom();
      },
      error: () => {
        if (this.destroyed) return;
        if (this.selectedConversation()?.conversationId !== conversationId) return;
        this.loadingMessages.set(false);
        this.messagesError.set('Không thể tải lịch sử hội thoại. Vui lòng thử lại.');
      }
    });
  }

  refreshAll(): void {
    this.loadConversations(this.listPage());
    const selected = this.selectedConversation();
    if (selected) {
      this.pollSelectedMessages(selected.conversationId);
    }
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
      this.sendReply();
    }
  }

  canSend(): boolean {
    return !this.sending() && (!!this.replyDraft.trim() || !!this.selectedFile());
  }

  sendReply(): void {
    const selected = this.selectedConversation();
    if (!selected || this.sending()) return;

    const trimmed = this.replyDraft.trim();
    const file = this.selectedFile();

    if (!trimmed && !file) {
      this.feedback.set({ type: 'error', text: 'Vui lòng nhập nội dung phản hồi hoặc chọn tệp đính kèm.' });
      return;
    }
    if (trimmed.length > 5000) {
      this.feedback.set({ type: 'error', text: 'Nội dung phản hồi không được vượt quá 5000 ký tự.' });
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

    this.messagingService.sendAdminMessage(selected.conversationId, trimmed, file).subscribe({
      next: (created) => {
        if (this.destroyed) return;
        this.appendUniqueMessages([created]);
        this.replyDraft = '';
        this.clearSelectedFile();
        this.sending.set(false);
        this.feedback.set({ type: 'success', text: 'Đã gửi phản hồi thành công.' });
        this.scrollToBottom();
        this.loadConversations(this.listPage(), true);
      },
      error: (err) => {
        if (this.destroyed) return;
        this.sending.set(false);
        const msg = err?.error?.message || 'Không thể gửi phản hồi. Vui lòng thử lại.';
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

  formatConversationPreview(conv: AdminConversationListItemResponse): string {
    const prefix =
      conv.lastMessageSenderRole === 'Admin' || conv.lastMessageSenderRole === 'Manager'
        ? 'Quản lý: '
        : '';
    if (conv.lastMessageContent) {
      return `${prefix}${conv.lastMessageContent}`;
    }
    if (conv.lastMessageHasAttachment) {
      return conv.lastMessageIsImage
        ? `${prefix}[Hình ảnh]`
        : `${prefix}[Tệp đính kèm] ${conv.lastMessageAttachmentName || ''}`.trim();
    }
    return 'Chưa có tin nhắn';
  }

  formatTime(isoUtc: string | null): string {
    if (!isoUtc) return '';
    try {
      return this.timeFormatter.format(new Date(isoUtc));
    } catch {
      return isoUtc;
    }
  }

  private startPolling(): void {
    this.stopPolling();
    this.pollTimer = setInterval(() => {
      if (this.destroyed) return;
      if (!this.isPollingList && !this.loadingList()) {
        this.isPollingList = true;
        this.loadConversations(this.listPage(), true);
      }
      const selected = this.selectedConversation();
      if (selected && !this.loadingMessages() && !this.sending()) {
        this.pollSelectedMessages(selected.conversationId);
      }
    }, 7000);
  }

  private stopPolling(): void {
    if (this.pollTimer !== null) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }

  private pollSelectedMessages(conversationId: string): void {
    if (this.isPollingMessages) return;
    const current = this.messages();
    const last = current.length > 0 ? current[current.length - 1] : null;

    this.isPollingMessages = true;
    this.messagingService
      .getAdminConversationMessages(
        conversationId,
        1,
        50,
        last?.sentAtUtc ?? null,
        last?.id ?? null
      )
      .subscribe({
        next: (res) => {
          this.isPollingMessages = false;
          if (this.destroyed) return;
          if (this.selectedConversation()?.conversationId !== conversationId) return;
          if (res.items.length > 0) {
            this.appendUniqueMessages(res.items);
            this.scrollToBottom();
          }
        },
        error: () => {
          this.isPollingMessages = false;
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
      const el = this.adminMessageScroll?.nativeElement;
      if (el) {
        el.scrollTop = el.scrollHeight;
      }
    }, 0);
  }
}

