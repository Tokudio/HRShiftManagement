export interface EmployeeConversationResponse {
  exists: boolean;
  conversationId: string | null;
  createdAtUtc: string | null;
  lastMessageAtUtc: string | null;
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
}

export interface AdminConversationPageResponse {
  items: AdminConversationListItemResponse[];
  totalCount: number;
  page: number;
  pageSize: number;
  hasNextPage: boolean;
}

