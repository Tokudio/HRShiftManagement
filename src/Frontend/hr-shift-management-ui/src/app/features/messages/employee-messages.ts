import { CommonModule } from '@angular/common';
import {
  Component,
  ElementRef,
  OnDestroy,
  OnInit,
  ViewChild,
  inject,
  signal
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageItemResponse } from '../../core/models/messaging.model';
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

  @ViewChild('messageScrollContainer')
  private messageScrollContainer?: ElementRef<HTMLDivElement>;

  readonly messages = signal<MessageItemResponse[]>([]);
  readonly conversationId = signal<string | null>(null);
  readonly loading = signal(true);
  readonly sending = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly feedback = signal<{ type: 'success' | 'error'; text: string } | null>(null);
  readonly hasPreviousPage = signal(false);
  readonly currentPage = signal(1);
  readonly pageSize = 50;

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

  onKeyDown(event: KeyboardEvent): void {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      this.sendMessage();
    }
  }

  sendMessage(): void {
    if (this.sending()) return;

    const trimmed = this.draftContent.trim();
    if (!trimmed) {
      this.feedback.set({ type: 'error', text: 'Vui lòng nhập nội dung tin nhắn.' });
      return;
    }
    if (trimmed.length > 5000) {
      this.feedback.set({ type: 'error', text: 'Tin nhắn không được vượt quá 5000 ký tự.' });
      return;
    }

    this.sending.set(true);
    this.feedback.set(null);

    this.messagingService.sendEmployeeMessage(trimmed).subscribe({
      next: (created) => {
        if (this.destroyed) return;
        this.conversationId.set(created.conversationId);
        this.appendUniqueMessages([created]);
        this.draftContent = '';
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
    }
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

