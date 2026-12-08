// Espelha os DTOs de GET /api/admin/user-activity (UserActivityListRequestDto e UserActivityResponseDtos)

// Faixa de inatividade calculada pelo último acesso; "finalNoticeSent" lista quem recebeu o aviso
// final do ciclo atual, ordenado pela data a partir da qual a conta pode ser excluída
export type UserActivityRange =
  | "all"
  | "last30"
  | "30to45"
  | "45to60"
  | "over60"
  | "noRecord"
  | "finalNoticeSent";

export type UserActivityFilters = {
  range: UserActivityRange;
  search?: string;
};

export type UserPlatform = "Mobile" | "Desktop" | "Unknown";

// Situação para a exclusão por inatividade (especificação 015), no momento da consulta.
// "UserNotFound" só aparece no detalhe (deletion-info).
export type InactiveAccountDeletionEligibility =
  | "Eligible"
  | "UserNotFound"
  | "PremiumActive"
  | "ReturnedAfterNotice"
  | "FinalNoticeNotSent"
  | "GracePeriodNotOver";

export type InactiveAccountDeletionRequestStatus = "Pending" | "Processing" | "Completed" | "Cancelled" | "Failed";

// Pedido de exclusão mais recente do usuário (sem o motivo informado pelo admin)
export interface UserActivityDeletionRequestStatusDto {
  status: InactiveAccountDeletionRequestStatus | string;
  requestedAt: string;
  finishedAt: string | null;
  // Código da regra que cancelou o pedido (ex.: "ReturnedAfterNotice")
  cancelReason: string | null;
  // Tipo do erro que fez o pedido falhar
  errorType: string | null;
}

// Sem presença (hasPresence = false), contadores e datas de acesso vêm nulos
export interface UserActivityItemDto {
  userId: string;
  displayName: string;
  email: string;
  userCreatedAt: string;
  plan: string;
  subscriptionStatus: string;
  isPremiumActive: boolean;
  hasPresence: boolean;
  loginCount: number | null;
  activeDaysCount: number | null;
  firstLoginAt: string | null;
  lastLoginAt: string | null;
  lastAccessAt: string | null;
  lastPlatform: UserPlatform | string | null;
  daysWithoutAccess: number | null;
  // Avisos de ausência do ciclo atual (especificação 014); nulos se não houve
  reminderSentAt: string | null;
  finalNoticeSentAt: string | null;
  deletionEligibleAt: string | null;
  // Desde quando a pessoa desativou os lembretes; nulo se estão ativos
  inactivityRemindersDisabledAt: string | null;
  // Com "GracePeriodNotOver", o prazo termina em deletionEligibleAt
  deletionEligibility: InactiveAccountDeletionEligibility | string;
  // Nulo se nunca houve pedido de exclusão
  deletionRequestStatus: UserActivityDeletionRequestStatusDto | null;
}

// Considera a busca, mas não a faixa
export interface UserActivitySummaryDto {
  totalUsers: number;
  accessedLast7Days: number;
  accessedLast30Days: number;
  withoutAccessOver45Days: number;
  withoutAccessOver60Days: number;
  withoutRecord: number;
}

export interface UserActivityListResponseDto {
  items: UserActivityItemDto[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
  summary: UserActivitySummaryDto;
  // Criação do registro de presença mais antigo; nulo se ainda não houver nenhum
  noRecordSince: string | null;
}

// GET /api/admin/user-activity/{userId}/deletion-info: contagens feitas na hora, no banco
export interface UserDataCollectionCountDto {
  collectionName: string;
  count: number;
}

export interface InactiveAccountDeletionInfoDto {
  userId: string;
  eligibility: InactiveAccountDeletionEligibility | string;
  deletionEligibleAt: string | null;
  // Na ordem de exclusão; o próprio cadastro do usuário não entra no total
  collections: UserDataCollectionCountDto[];
  totalDocuments: number;
  // Conexões não desconectadas, cujo consentimento a exclusão tenta revogar
  activeBankConnectionCount: number;
  hasActiveBankConnection: boolean;
}

// POST /api/admin/user-activity/{userId}/inactive-deletion (só Admin): o e-mail digitado precisa ser o
// do usuário; o motivo tem de 10 a 500 caracteres
export interface InactiveAccountDeletionRequestDto {
  confirmEmail: string;
  reason: string;
}

// Pedido criado ou, com alreadyQueued, o pedido ativo que já existia
export interface InactiveAccountDeletionRequestResponseDto {
  requestId: string;
  userId: string;
  status: InactiveAccountDeletionRequestStatus | string;
  requestedAt: string;
  alreadyQueued: boolean;
}
