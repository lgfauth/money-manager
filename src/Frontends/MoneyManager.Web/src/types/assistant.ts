// Tipos do assistente financeiro (especificação 009), espelhando os DTOs da API Operacional.

export type AssistantUnavailableReason = "disabled" | "cost_cap_reached";

/** GET /api/assistant/quota — AssistantQuotaResponseDto */
export interface AssistantQuotaDto {
  dailyQuota: number;
  used: number;
  remaining: number;
  /** Instante (UTC) da renovação: meia-noite de Brasília. */
  resetsAt: string;
  isAvailable: boolean;
  unavailableReason: AssistantUnavailableReason | null;
  consentAccepted: boolean;
  /** Versão atual do texto de consentimento, enviada no aceite. */
  consentVersion: string;
  consentAcceptedAt: string | null;
}

export type AssistantColumnKind = "text" | "money" | "date" | "number";

export interface AssistantDisplayColumnDto {
  key: string;
  label: string;
  kind: AssistantColumnKind;
}

/** Fonte de uma tabela e os filtros que a página /transactions aceita pela URL. */
export interface AssistantDisplaySourceDto {
  itemCount: number;
  startDate: string | null;
  endDate: string | null;
  categoryId: string | null;
  accountId: string | null;
  /** "Income" ou "Expense", como o filtro type da página. */
  transactionType: string | null;
  /** "bank" ou "card". */
  tab: string | null;
  hasTextFilter: boolean;
}

/** Tabela montada pela API a partir do resultado de uma ferramenta (evento tool_end). */
export interface AssistantDisplayBlockDto {
  toolName: string;
  title: string;
  columns: AssistantDisplayColumnDto[];
  /** Valores em texto invariante (dinheiro como "1234.56", datas como "2026-10-01"). */
  rows: Record<string, string | null>[];
  source: AssistantDisplaySourceDto | null;
}

// --- Alterações propostas (cartão de confirmação) ---

export type AssistantPendingActionStatus = "Pending" | "Confirmed" | "Cancelled" | "Expired";

/** Situação de uma transação dentro de um lote: aplicada, falhou, não selecionada ou ainda pendente. */
export type AssistantPendingActionItemStatus = "Pending" | "Applied" | "Failed" | "NotSelected";

/** Uma transação de uma recategorização em lote — AssistantPendingActionItemResponseDto. */
export interface AssistantPendingActionItemDto {
  /** Identifica o item na confirmação seletiva. */
  transactionId: string;
  source: "Account" | "Card";
  description: string;
  date: string;
  amount: number;
  currency: string;
  installments: number;
  fromCategoryName: string;
  toCategoryName: string;
  status: AssistantPendingActionItemStatus;
  failureMessage: string | null;
}

/**
 * Alteração proposta pelo assistente — AssistantPendingActionResponseDto. Nada é gravado até o
 * usuário confirmar (POST /api/assistant/actions/{id}/confirm).
 */
export interface AssistantPendingActionDto {
  id: string;
  messageId: string;
  /** "Recategorize" (uma transação) ou "RecategorizeBatch" (lote, em items). */
  type: "Recategorize" | "RecategorizeBatch";
  status: AssistantPendingActionStatus;
  /** "Account" (transação de conta) ou "Card" (compra de cartão); vazio no lote. */
  source: "Account" | "Card" | "";
  description: string;
  date: string;
  /** Valor da transação ou valor total da compra. */
  amount: number;
  currency: string;
  /** Parcelas da compra; 1 para transação de conta ou compra à vista. */
  installments: number;
  fromCategoryName: string;
  toCategoryName: string;
  expiresAt: string;
  resolvedAt: string | null;
  /** Transações do lote; vazia na proposta individual. */
  items: AssistantPendingActionItemDto[];
}

/** Corpo opcional da confirmação — ConfirmAssistantActionRequestDto. Sem a lista, todas. */
export interface ConfirmAssistantActionRequestDto {
  transactionIds?: string[];
}

// --- Conversas e avaliações ---

/** Conversa na lista do painel — AssistantConversationResponseDto */
export interface AssistantConversationDto {
  id: string;
  title: string;
  messageCount: number;
  lastMessageAt: string;
  createdAt: string;
}

export type AssistantFeedbackRating = "up" | "down";

/** Motivos rápidos do 👎, os mesmos aceitos pela API. */
export type AssistantFeedbackReason = "wrong" | "misunderstood" | "slow" | "other";

/** POST /api/assistant/messages/{id}/feedback — AssistantFeedbackRequestDto */
export interface AssistantFeedbackRequestDto {
  rating: AssistantFeedbackRating;
  reason?: AssistantFeedbackReason | null;
  comment?: string | null;
}

/** AssistantFeedbackResponseDto */
export interface AssistantFeedbackDto {
  messageId: string;
  rating: AssistantFeedbackRating;
  reason: AssistantFeedbackReason | null;
  comment: string | null;
  createdAt: string;
  updatedAt: string;
}

/** Mensagem do histórico — AssistantConversationMessageResponseDto */
export interface AssistantConversationMessageDto {
  id: string;
  role: "User" | "Assistant";
  content: string;
  status: "Processing" | "Ok" | "Error" | "Timeout" | "Refused";
  createdAt: string;
  displayBlocks: AssistantDisplayBlockDto[];
  /** Cartões de confirmação, com a situação atual. */
  pendingActions: AssistantPendingActionDto[];
  feedback: AssistantFeedbackDto | null;
}

/** GET /api/assistant/conversations/{id}/messages — AssistantConversationHistoryResponseDto */
export interface AssistantConversationHistoryDto {
  conversation: AssistantConversationDto;
  messages: AssistantConversationMessageDto[];
}

// --- Eventos do streaming (SSE) ---

export interface AssistantToolStartEvent {
  toolUseId: string;
  toolName: string;
  label: string;
}

export interface AssistantToolEndEvent {
  toolUseId: string;
  toolName: string;
  isSuccess: boolean;
  display: AssistantDisplayBlockDto | null;
}

export interface AssistantPendingActionEvent {
  toolUseId: string;
  action: AssistantPendingActionDto;
}

export interface AssistantTextDeltaEvent {
  text: string;
}

export interface AssistantDoneEvent {
  conversationId: string;
  messageId: string;
  status: "Ok" | "Refused";
  remainingQuota: number;
  costUsd: number | null;
}

export interface AssistantErrorEvent {
  conversationId: string | null;
  messageId: string | null;
  status: "Error" | "Timeout";
  errorCode: string;
  message: string;
}

export type AssistantStreamEvent =
  | { event: "tool_start"; data: AssistantToolStartEvent }
  | { event: "tool_end"; data: AssistantToolEndEvent }
  | { event: "pending_action"; data: AssistantPendingActionEvent }
  | { event: "text_delta"; data: AssistantTextDeltaEvent }
  | { event: "done"; data: AssistantDoneEvent }
  | { event: "error"; data: AssistantErrorEvent };

// --- Estado do painel ---

export interface AssistantToolActivity {
  toolUseId: string;
  label: string;
  isRunning: boolean;
  isSuccess: boolean;
}

export type AssistantChatStatus = "streaming" | "ok" | "refused" | "error";

/** Cartão de confirmação no painel; failureMessage vem da API quando confirmar ou cancelar não é possível. */
export interface AssistantChatAction extends AssistantPendingActionDto {
  failureMessage?: string;
}

export interface AssistantChatMessage {
  /** Id local; a resposta recebe também o id da API no evento done/error. */
  id: string;
  role: "user" | "assistant";
  text: string;
  status: AssistantChatStatus;
  tools: AssistantToolActivity[];
  displayBlocks: AssistantDisplayBlockDto[];
  /** Alterações propostas pelo assistente, cada uma com seu cartão de confirmação. */
  actions: AssistantChatAction[];
  /** Mensagem de erro mostrada abaixo do texto já recebido. */
  errorMessage?: string;
  /** Id da mensagem na API; só respostas com id podem ser avaliadas. */
  messageId?: string;
  feedback?: AssistantFeedbackDto | null;
}

export type AssistantPanelView = "chat" | "history";
