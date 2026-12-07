// Espelha os DTOs de GET /api/admin/user-activity (UserActivityListRequestDto e UserActivityResponseDtos)

// Faixa de inatividade calculada pelo último acesso
export type UserActivityRange = "all" | "last30" | "30to45" | "45to60" | "over60" | "noRecord";

export type UserActivityFilters = {
  range: UserActivityRange;
  search?: string;
};

export type UserPlatform = "Mobile" | "Desktop" | "Unknown";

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
