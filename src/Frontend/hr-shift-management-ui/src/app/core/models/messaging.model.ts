export interface EmployeeConversationResponse {
  exists: boolean;
  conversationId: string | null;
  createdAtUtc: string | null;
  lastMessageAtUtc: string | null;
}

export interface MessageAttachmentResponse {
  originalFileName: string;
  contentType: string;
  fileSizeBytes: number;
  isImage: boolean;
  downloadUrl: string;
}

export interface MessageItemResponse {
  id: string;
  conversationId: string;
  senderId: string;
  senderName: string;
  senderRole: string;
  isMine: boolean;
  content: string;
  sentAtUtc: string;
  attachment?: MessageAttachmentResponse | null;
}

export interface MessagePageResponse {
  conversationId: string | null;
  items: MessageItemResponse[];
  totalCount: number;
  page: number;
  pageSize: number;
  hasNextPage: boolean;
  hasPreviousPage: boolean;
}

export interface AdminConversationListItemResponse {
  conversationId: string;
  employeeId: string;
  employeeName: string;
  employeeCode: string | null;
  lastMessageContent: string | null;
  lastMessageSenderRole: string | null;
  lastMessageAtUtc: string | null;
  createdAtUtc: string;
  lastMessageHasAttachment?: boolean;
  lastMessageIsImage?: boolean;
  lastMessageAttachmentName?: string | null;
}

export interface AdminConversationPageResponse {
  items: AdminConversationListItemResponse[];
  totalCount: number;
  page: number;
  pageSize: number;
  hasNextPage: boolean;
}

export const MESSAGE_ATTACHMENT_MAX_BYTES = 10 * 1024 * 1024;
export const MESSAGE_ATTACHMENT_ACCEPT =
  '.jpg,.jpeg,.png,.webp,.gif,.pdf,.doc,.docx,.xls,.xlsx,.txt';

const IMAGE_EXTENSIONS = new Set(['.jpg', '.jpeg', '.png', '.webp', '.gif']);
const ALLOWED_EXTENSIONS = new Set([
  '.jpg',
  '.jpeg',
  '.png',
  '.webp',
  '.gif',
  '.pdf',
  '.doc',
  '.docx',
  '.xls',
  '.xlsx',
  '.txt'
]);

export function getFileExtension(fileName: string): string {
  const dotIndex = fileName.lastIndexOf('.');
  return dotIndex >= 0 ? fileName.slice(dotIndex).toLowerCase() : '';
}

export function isImageAttachmentFile(file: File): boolean {
  return IMAGE_EXTENSIONS.has(getFileExtension(file.name));
}

export function validateMessageAttachmentFile(file: File): string | null {
  if (!file || file.size <= 0) {
    return 'Tệp đính kèm không được rỗng (0 byte).';
  }
  if (file.size > MESSAGE_ATTACHMENT_MAX_BYTES) {
    return 'Dung lượng tệp đính kèm vượt quá giới hạn tối đa 10 MB.';
  }
  const ext = getFileExtension(file.name);
  if (!ALLOWED_EXTENSIONS.has(ext)) {
    return 'Định dạng tệp không được hỗ trợ. Chỉ chấp nhận ảnh (.jpg, .jpeg, .png, .webp, .gif) và tài liệu (.pdf, .doc, .docx, .xls, .xlsx, .txt).';
  }
  return null;
}

export function formatAttachmentSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(bytes < 10 * 1024 ? 1 : 0)} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function getAttachmentBadgeLabel(fileName: string): string {
  const ext = getFileExtension(fileName).replace('.', '').toUpperCase();
  return ext || 'FILE';
}

