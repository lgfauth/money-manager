"use client";

import { clearAdminToken, getAdminToken } from "@/lib/admin-auth";
import type {
  EmailTemplateDto,
  EmailTemplatePreviewDto,
  EmailTemplateSendTestResponseDto,
  EmailTemplateSummaryDto,
  EmailTemplateUpdateRequestDto,
} from "@/types/email-template";
import type { AdminUserSubscriptionDto } from "@/types/subscription";
import type {
  InactiveAccountDeletionInfoDto,
  InactiveAccountDeletionRequestDto,
  InactiveAccountDeletionRequestResponseDto,
  UserActivityFilters,
  UserActivityListResponseDto,
} from "@/types/user-activity";

const rawApiUrl = process.env.NEXT_PUBLIC_ADMIN_API_URL?.trim();
const API_URL = rawApiUrl && !rawApiUrl.includes("__NEXT_PUBLIC_ADMIN_API_URL_PLACEHOLDER__")
  ? rawApiUrl
  : "/api/proxy";
const IS_PROXY_MODE = API_URL === "/api/proxy";

function resolvePath(path: string): string {
  if (!IS_PROXY_MODE) {
    return path;
  }

  // In proxy mode, /api/proxy forwards to ADMIN_API_URL root.
  // Strip the first "/api" to avoid browser URLs like /api/proxy/api/...
  if (path.startsWith("/api/")) {
    return path.substring(4);
  }

  return path;
}

// Erro HTTP de uma chamada à API, com o status para tratar casos como 403 e 404 (mesma mensagem de antes)
export class AdminApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
  ) {
    super(message);
    this.name = "AdminApiError";
  }
}

async function request<T>(path: string): Promise<T> {
  const token = getAdminToken();
  const response = await fetch(`${API_URL}${resolvePath(path)}`, {
    headers: {
      "Content-Type": "application/json",
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    cache: "no-store",
  });

  if (response.status === 401) {
    clearAdminToken();
    window.location.href = "/login";
    throw new Error("Unauthorized");
  }

  if (!response.ok) {
    const text = await response.text();
    throw new AdminApiError(text || `HTTP ${response.status}`, response.status);
  }

  return response.json() as Promise<T>;
}

async function postJson<TResponse, TBody>(path: string, body: TBody): Promise<TResponse> {
  const token = getAdminToken();
  const response = await fetch(`${API_URL}${resolvePath(path)}`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify(body),
  });

  if (response.status === 401) {
    clearAdminToken();
    window.location.href = "/login";
    throw new Error("Unauthorized");
  }

  if (!response.ok) {
    const text = await response.text();
    throw new AdminApiError(text || `HTTP ${response.status}`, response.status);
  }

  return response.json() as Promise<TResponse>;
}

async function putJson<TResponse, TBody>(path: string, body: TBody): Promise<TResponse> {
  const token = getAdminToken();
  const response = await fetch(`${API_URL}${resolvePath(path)}`, {
    method: "PUT",
    headers: {
      "Content-Type": "application/json",
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify(body),
  });

  if (response.status === 401) {
    clearAdminToken();
    window.location.href = "/login";
    throw new Error("Unauthorized");
  }

  if (!response.ok) {
    const text = await response.text();
    throw new AdminApiError(text || `HTTP ${response.status}`, response.status);
  }

  return response.json() as Promise<TResponse>;
}

export type SystemStatus = {
  apiStatus: string;
  mongoStatus: string;
  workerStatus: string;
  timestampUtc: string;
  environment: string;
};

export type JobHistoryItem = {
  jobName: string;
  lastStatus: string;
  lastRunAtUtc?: string;
  lastDurationMs?: number;
  notes: string;
};

export type JobExecutionHistoryEntry = {
  correlationId: string;
  jobName: string;
  status: string;
  startedAtUtc: string;
  finishedAtUtc?: string;
  durationMs: number;
  workerName?: string;
  triggeredAtUtc?: string;
  errorMessage?: string;
};

export type JobCommandResponse = {
  commandId: string;
  jobName: string;
  commandType: string;
  status: string;
  requestedAtUtc: string;
  alreadyQueued: boolean;
};

export type UpdateJobScheduleRequest = {
  timeZoneId?: string;
  hour: number;
  minute: number;
  loopDelaySeconds: number;
  reason?: string;
};

export type JobScheduleResponse = {
  jobName: string;
  timeZoneId?: string;
  hour: number;
  minute: number;
  loopDelaySeconds: number;
  lastChangedAtUtc?: string;
  lastChangedBy?: string;
};

export type MetricsSummary = {
  windowStartedAtUtc: string;
  windowEndedAtUtc: string;
  http5xxCount: number;
  http4xxCount: number;
  apiP95Ms?: number;
  jobFailures: number;
};

export type AdminTargetUserRequest = {
  targetUserId: string;
  reason?: string;
};

export type AdminCommandResult<T> = {
  success: boolean;
  message: string;
  result: T;
};

export type AuditActionItem = {
  id: string;
  action: string;
  operatorUsername: string;
  targetUserId: string;
  isSuccess: boolean;
  errorMessage?: string;
  parametersJson?: string;
  resultJson?: string;
  createdAtUtc: string;
};

export type AdminMonthlyAuditReport = {
  year: number;
  month: number;
  totalActions: number;
  successfulActions: number;
  failedActions: number;
  successRate: number;
  actionCounts: Record<string, number>;
  roleCounts: Record<string, number>;
  uniqueOperators: number;
  uniqueTargetUsers: number;
  topActions: AuditActionItem[];
};

export type FinancialMaintenanceSummary = {
  recalculatedCount?: number;
  totalCards?: number;
  createdCount?: number;
  cardsProcessed?: number;
  invoicesCreated?: number;
  transactionsLinked?: number;
  errors?: string[];
  accountsProcessed?: number;
  invoicesRecalculated?: number;
};

export async function getSystemStatus(): Promise<SystemStatus> {
  return request<SystemStatus>("/api/admin/system-status");
}

export async function getJobsHistory(): Promise<JobHistoryItem[]> {
  return request<JobHistoryItem[]>("/api/admin/jobs/history");
}

export async function getJobHistory(jobName: string, limit = 10): Promise<JobExecutionHistoryEntry[]> {
  return request<JobExecutionHistoryEntry[]>(`/api/admin/jobs/${encodeURIComponent(jobName)}/history?limit=${limit}`);
}

export async function runJobNow(jobName: string, reason?: string): Promise<JobCommandResponse> {
  return postJson<JobCommandResponse, { reason?: string }>(
    `/api/admin/jobs/${encodeURIComponent(jobName)}/run-now`,
    { reason },
  );
}

export async function pauseJob(jobName: string, reason?: string): Promise<JobCommandResponse> {
  return postJson<JobCommandResponse, { reason?: string }>(
    `/api/admin/jobs/${encodeURIComponent(jobName)}/pause`,
    { reason },
  );
}

export async function resumeJob(jobName: string, reason?: string): Promise<JobCommandResponse> {
  return postJson<JobCommandResponse, { reason?: string }>(
    `/api/admin/jobs/${encodeURIComponent(jobName)}/resume`,
    { reason },
  );
}

export async function updateJobSchedule(jobName: string, input: UpdateJobScheduleRequest): Promise<JobScheduleResponse> {
  const token = getAdminToken();
  const response = await fetch(`${API_URL}${resolvePath(`/api/admin/jobs/${encodeURIComponent(jobName)}/schedule`)}`, {
    method: "PUT",
    headers: {
      "Content-Type": "application/json",
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify(input),
  });

  if (response.status === 401) {
    clearAdminToken();
    window.location.href = "/login";
    throw new Error("Unauthorized");
  }

  if (!response.ok) {
    const text = await response.text();
    throw new Error(text || `HTTP ${response.status}`);
  }

  return response.json() as Promise<JobScheduleResponse>;
}

export async function getMetricsSummary(): Promise<MetricsSummary> {
  return request<MetricsSummary>("/api/admin/metrics/summary");
}

export async function reconcileCreditCards(
  input: AdminTargetUserRequest,
): Promise<AdminCommandResult<FinancialMaintenanceSummary>> {
  return postJson<AdminCommandResult<FinancialMaintenanceSummary>, AdminTargetUserRequest>(
    "/api/admin/reconcile-credit-cards",
    input,
  );
}

export async function recalculateInvoices(
  input: AdminTargetUserRequest,
): Promise<AdminCommandResult<FinancialMaintenanceSummary>> {
  return postJson<AdminCommandResult<FinancialMaintenanceSummary>, AdminTargetUserRequest>(
    "/api/admin/recalculate-invoices",
    input,
  );
}

export async function createMissingOpenInvoices(
  input: AdminTargetUserRequest,
): Promise<AdminCommandResult<FinancialMaintenanceSummary>> {
  return postJson<AdminCommandResult<FinancialMaintenanceSummary>, AdminTargetUserRequest>(
    "/api/admin/create-missing-open-invoices",
    input,
  );
}

export async function migrateCreditCardInvoices(
  input: AdminTargetUserRequest,
): Promise<AdminCommandResult<FinancialMaintenanceSummary>> {
  return postJson<AdminCommandResult<FinancialMaintenanceSummary>, AdminTargetUserRequest>(
    "/api/admin/migrate-credit-card-invoices",
    input,
  );
}

export type OpenBankingCategoriesMigrationResult = {
  totalCandidates: number;
  migratedCount: number;
  skippedCount: number;
  errors: string[];
};

// Migração retroativa e global (todos os usuários elegíveis) — idempotente.
export async function migrateOpenBankingCategories(
  reason: string,
): Promise<OpenBankingCategoriesMigrationResult> {
  return postJson<OpenBankingCategoriesMigrationResult, { reason: string }>(
    "/api/admin/maintenance/openbanking-categories/migrate",
    { reason },
  );
}

export type OpenBankingRecategorizeResult = {
  totalCandidates: number;
  usersProcessed: number;
  skippedCount: number;
  recategorizedTransactions: number;
  errors: string[];
};

// Recategoriza transações sincronizadas sem categoria; targetUserId vazio = todos os elegíveis.
export async function recategorizeOpenBankingTransactions(
  reason: string,
  targetUserId?: string,
): Promise<OpenBankingRecategorizeResult> {
  return postJson<OpenBankingRecategorizeResult, { reason: string; targetUserId?: string }>(
    "/api/admin/maintenance/openbanking-categories/recategorize",
    { reason, targetUserId: targetUserId || undefined },
  );
}

export type BankFullResyncResult = {
  totalConnections: number;
  connectionsReset: number;
  accountsReset: number;
  syncCommandQueued: boolean;
  commandId: string;
  alreadyQueued: boolean;
};

// Reseta a janela de sync das conexões bancárias (re-busca desde o CutoffDate) e dispara o BankSyncWorker.
export async function fullResyncBankConnections(
  reason: string,
  targetUserId?: string,
): Promise<BankFullResyncResult> {
  return postJson<BankFullResyncResult, { reason: string; targetUserId?: string }>(
    "/api/admin/maintenance/bank-connections/full-resync",
    { reason, targetUserId: targetUserId || undefined },
  );
}

export type OrphanUserDataCollectionResult = {
  collectionName: string;
  orphanUserIds: number;
  documents: number;
};

export type OrphanUserDataCleanupResult = {
  executed: boolean;
  totalDocuments: number;
  orphanUserIds: number;
  collections: OrphanUserDataCollectionResult[];
};

// Dados órfãos de contas excluídas: a simulação só conta, por coleção (Operator).
export async function simulateOrphanUserDataCleanup(reason: string): Promise<OrphanUserDataCleanupResult> {
  return postJson<OrphanUserDataCleanupResult, { reason: string }>(
    "/api/admin/maintenance/orphan-user-data/simulate",
    { reason },
  );
}

// Apaga definitivamente os dados órfãos (somente Admin; 403 para os demais papéis).
export async function deleteOrphanUserData(reason: string): Promise<OrphanUserDataCleanupResult> {
  return postJson<OrphanUserDataCleanupResult, { reason: string }>(
    "/api/admin/maintenance/orphan-user-data/delete",
    { reason },
  );
}

export async function getAuditActions(
  limit = 50,
  targetUserId?: string,
  action?: string,
): Promise<AuditActionItem[]> {
  const params = new URLSearchParams();
  params.set("limit", String(limit));

  if (targetUserId) {
    params.set("targetUserId", targetUserId);
  }

  if (action) {
    params.set("action", action);
  }

  const query = params.toString();
  return request<AuditActionItem[]>(`/api/admin/audit/actions?${query}`);
}

export async function getMonthlyAuditReport(year: number, month: number): Promise<AdminMonthlyAuditReport> {
  const params = new URLSearchParams();
  params.set("year", String(year));
  params.set("month", String(month));

  return request<AdminMonthlyAuditReport>(`/api/admin/audit/report/monthly?${params.toString()}`);
}

// ── Legal Documents ──────────────────────────────────────────────────────────

export type LegalDocumentSummary = {
  slug: string;
  title: string;
  version: string;
  lastUpdatedAt: string;
  updatedBy: string;
};

export type LegalDocumentDetail = LegalDocumentSummary & {
  content: string;
};

export type UpdateLegalDocumentRequest = {
  title: string;
  content: string;
  version: string;
};

export type PreviewLegalDocumentRequest = {
  content: string;
};

export type PreviewLegalDocumentResponse = {
  html: string;
};

export async function getLegalDocuments(): Promise<LegalDocumentSummary[]> {
  return request<LegalDocumentSummary[]>("/api/admin/documents");
}

export async function getLegalDocument(slug: string): Promise<LegalDocumentDetail> {
  return request<LegalDocumentDetail>(`/api/admin/documents/${slug}`);
}

export async function updateLegalDocument(slug: string, body: UpdateLegalDocumentRequest): Promise<LegalDocumentDetail> {
  return putJson<LegalDocumentDetail, UpdateLegalDocumentRequest>(`/api/admin/documents/${slug}`, body);
}

export async function previewLegalDocument(content: string): Promise<PreviewLegalDocumentResponse> {
  return postJson<PreviewLegalDocumentResponse, PreviewLegalDocumentRequest>("/api/admin/documents/preview", { content });
}

// ── Assinaturas (Premium) ──────────────────────────────────────────────────────

export async function getSubscriptions(page = 1, pageSize = 20): Promise<AdminUserSubscriptionDto[]> {
  return request<AdminUserSubscriptionDto[]>(`/api/admin/subscriptions?page=${page}&pageSize=${pageSize}`);
}

export async function activatePremium(userId: string, durationDays: number): Promise<AdminUserSubscriptionDto> {
  return postJson<AdminUserSubscriptionDto, { durationDays: number }>(
    `/api/admin/subscriptions/${encodeURIComponent(userId)}/activate`,
    { durationDays },
  );
}

export async function revokePremium(userId: string): Promise<AdminUserSubscriptionDto> {
  return postJson<AdminUserSubscriptionDto, Record<string, never>>(
    `/api/admin/subscriptions/${encodeURIComponent(userId)}/revoke`,
    {},
  );
}

// ── Uso dos usuários ──────────────────────────────────────────────────────────

// Listagem paginada no servidor, com resumo (qualquer papel). A busca vazia é omitida.
export async function getUserActivity(
  filters: UserActivityFilters,
  page: number,
  pageSize = 20,
): Promise<UserActivityListResponseDto> {
  const params = new URLSearchParams({ range: filters.range, page: String(page), pageSize: String(pageSize) });
  const search = filters.search?.trim();
  if (search) params.set("search", search);
  return request<UserActivityListResponseDto>(`/api/admin/user-activity?${params.toString()}`);
}

// Elegibilidade para a exclusão por inatividade, documentos por coleção e conexão bancária ativa
// (qualquer papel; 404 se o usuário não existe ou foi excluído).
export async function getUserDeletionInfo(userId: string): Promise<InactiveAccountDeletionInfoDto> {
  return request<InactiveAccountDeletionInfoDto>(
    `/api/admin/user-activity/${encodeURIComponent(userId)}/deletion-info`,
  );
}

// Pede a exclusão de uma conta inativa; o Worker executa em seguida (só Admin; 400 com `code` para
// conta não elegível ou e-mail diferente, 404 para usuário inexistente).
export async function requestInactiveAccountDeletion(
  userId: string,
  body: InactiveAccountDeletionRequestDto,
): Promise<InactiveAccountDeletionRequestResponseDto> {
  return postJson<InactiveAccountDeletionRequestResponseDto, InactiveAccountDeletionRequestDto>(
    `/api/admin/user-activity/${encodeURIComponent(userId)}/inactive-deletion`,
    body,
  );
}

// ── Templates de e-mail ───────────────────────────────────────────────────────

function emailTemplatePath(type: string): string {
  return `/api/admin/email-templates/${encodeURIComponent(type)}`;
}

// Um item por tipo de e-mail, com o template salvo ou o padrão (qualquer papel).
export async function getEmailTemplates(): Promise<EmailTemplateSummaryDto[]> {
  return request<EmailTemplateSummaryDto[]>("/api/admin/email-templates");
}

export async function getEmailTemplate(type: string): Promise<EmailTemplateDto> {
  return request<EmailTemplateDto>(emailTemplatePath(type));
}

// Monta o e-mail com o texto enviado, sem salvar, e os dados de exemplo (qualquer papel; 400 se inválido).
export async function previewEmailTemplate(type: string, body: EmailTemplateUpdateRequestDto): Promise<EmailTemplatePreviewDto> {
  return postJson<EmailTemplatePreviewDto, EmailTemplateUpdateRequestDto>(`${emailTemplatePath(type)}/preview`, body);
}

// Somente Admin (403 para os demais papéis); o próximo e-mail enviado pelo Worker usa o texto novo.
export async function updateEmailTemplate(type: string, body: EmailTemplateUpdateRequestDto): Promise<EmailTemplateDto> {
  return putJson<EmailTemplateDto, EmailTemplateUpdateRequestDto>(emailTemplatePath(type), body);
}

// Grava na fila um e-mail de teste com o template salvo e os dados de exemplo (somente Admin).
export async function sendEmailTemplateTest(type: string, toEmail: string): Promise<EmailTemplateSendTestResponseDto> {
  return postJson<EmailTemplateSendTestResponseDto, { toEmail: string }>(`${emailTemplatePath(type)}/send-test`, { toEmail });
}

// ── Assistente financeiro ─────────────────────────────────────────────────────

export type AssistantSettings = {
  enabled: boolean;
  model: string;
  dailyQuota: number;
  monthlyCostCapUsd: number;
  errorAlertThresholdPercent: number;
  updatedBy: string;
  updatedAt: string;
  availableModels: string[];
};

export type UpdateAssistantSettingsRequest = {
  enabled: boolean;
  model: string;
  dailyQuota: number;
  monthlyCostCapUsd: number;
  errorAlertThresholdPercent: number;
};

export type AssistantPrompt = {
  id: string;
  version: number;
  content: string;
  isActive: boolean;
  notes?: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
};

export type CreateAssistantPromptRequest = {
  content: string;
  notes?: string;
};

export type ActivateAssistantPromptResponse = {
  previousVersion: number | null;
  activeVersion: number;
};

export async function getAssistantSettings(): Promise<AssistantSettings> {
  return request<AssistantSettings>("/api/admin/assistant/settings");
}

// Somente Admin (403 para os demais papéis); vale na próxima pergunta, sem reiniciar a API.
export async function updateAssistantSettings(body: UpdateAssistantSettingsRequest): Promise<AssistantSettings> {
  return putJson<AssistantSettings, UpdateAssistantSettingsRequest>("/api/admin/assistant/settings", body);
}

export async function getAssistantPrompts(): Promise<AssistantPrompt[]> {
  return request<AssistantPrompt[]>("/api/admin/assistant/prompts");
}

// Cria a próxima versão desativada (somente Admin).
export async function createAssistantPrompt(body: CreateAssistantPromptRequest): Promise<AssistantPrompt> {
  return postJson<AssistantPrompt, CreateAssistantPromptRequest>("/api/admin/assistant/prompts", body);
}

// Ativa a versão e desativa a anterior (somente Admin).
export async function activateAssistantPrompt(version: number): Promise<ActivateAssistantPromptResponse> {
  return postJson<ActivateAssistantPromptResponse, Record<string, never>>(
    `/api/admin/assistant/prompts/${version}/activate`,
    {},
  );
}

// ── Assistente: Dashboard ─────────────────────────────────────────────────────

export type AssistantMetricsGranularity = "day" | "week";

// Datas de Brasília ("AAAA-MM-DD"), com os dois dias incluídos.
export type AssistantMetricsPeriod = {
  from: string;
  to: string;
};

// Taxas de 0 a 1; nulas quando não há base (a tela mostra "—").
export type AssistantKpis = {
  questions: number;
  activeUsers: number;
  answers: number;
  ratedAnswers: number;
  thumbsUp: number;
  thumbsDown: number;
  satisfaction: number | null;
  ratedRate: number | null;
  errors: number;
  errorRate: number | null;
  latencyP50Ms: number | null;
  latencyP95Ms: number | null;
  totalCostUsd: number;
  averageCostUsd: number | null;
  averageIterations: number | null;
};

export type AssistantMetricsPoint = {
  date: string;
  questions: number;
  activeUsers: number;
  errors: number;
  thumbsUp: number;
  thumbsDown: number;
  satisfaction: number | null;
  costUsd: number;
};

export type AssistantPromptSatisfaction = {
  promptVersion: number | null;
  answers: number;
  thumbsUp: number;
  thumbsDown: number;
  satisfaction: number | null;
};

export type AssistantNegativeFeedback = {
  messageId: string;
  conversationId: string;
  answeredAt: string;
  ratedAt: string;
  reason: string | null;
  comment: string;
  promptVersion: number | null;
};

export type AssistantAlert = {
  code: "cost_cap_reached" | "error_rate_high" | string;
  message: string;
};

export type AssistantMetricsStatus = {
  monthCostUsd: number;
  monthlyCostCapUsd: number;
  todayQuestions: number;
  todayErrors: number;
  errorAlertThresholdPercent: number;
};

export type AssistantMetrics = {
  period: AssistantMetricsPeriod;
  previousPeriod: AssistantMetricsPeriod;
  granularity: AssistantMetricsGranularity;
  current: AssistantKpis;
  previous: AssistantKpis;
  series: AssistantMetricsPoint[];
  byPromptVersion: AssistantPromptSatisfaction[];
  recentNegativeFeedback: AssistantNegativeFeedback[];
  status: AssistantMetricsStatus;
  alerts: AssistantAlert[];
  isTruncated: boolean;
};

export type AssistantToolMetrics = {
  toolName: string;
  calls: number;
  errors: number;
  errorRate: number | null;
  averageDurationMs: number | null;
  answers: number;
  thumbsUp: number;
  thumbsDown: number;
  satisfaction: number | null;
};

export type AssistantToolMetricsResponse = {
  period: AssistantMetricsPeriod;
  tools: AssistantToolMetrics[];
  isTruncated: boolean;
};

function metricsQuery(period: AssistantMetricsPeriod, granularity?: AssistantMetricsGranularity): string {
  const params = new URLSearchParams({ from: period.from, to: period.to });
  if (granularity) params.set("granularity", granularity);
  return params.toString();
}

// KPIs, séries, comparação com o período anterior de mesmo tamanho e alertas (qualquer papel).
export async function getAssistantMetrics(
  period: AssistantMetricsPeriod,
  granularity: AssistantMetricsGranularity,
): Promise<AssistantMetrics> {
  return request<AssistantMetrics>(`/api/admin/assistant/metrics?${metricsQuery(period, granularity)}`);
}

export async function getAssistantToolMetrics(period: AssistantMetricsPeriod): Promise<AssistantToolMetricsResponse> {
  return request<AssistantToolMetricsResponse>(`/api/admin/assistant/tools/metrics?${metricsQuery(period)}`);
}

// ── Assistente: explorador de conversas ───────────────────────────────────────

export type AssistantMessageRatingFilter = "up" | "down" | "none";
export type AssistantMessageStatusFilter = "Ok" | "Refused" | "Error" | "Timeout";

export type AssistantMessageFilters = {
  rating?: AssistantMessageRatingFilter;
  status?: AssistantMessageStatusFilter;
  tool?: string;
  userId?: string;
  from?: string;
  to?: string;
};

// Resposta na lista, sem o texto da pergunta nem da resposta.
export type AssistantMessageItem = {
  id: string;
  conversationId: string;
  createdAt: string;
  userId: string;
  maskedEmail: string | null;
  status: string;
  errorCode: string | null;
  rating: "up" | "down" | null;
  feedbackReason: string | null;
  tools: string[];
  costUsd: number | null;
  latencyMs: number;
  iterations: number;
  promptVersion: number | null;
  model: string | null;
};

export type AssistantMessagePage = {
  items: AssistantMessageItem[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
};

export type AssistantMessageToolCall = {
  name: string;
  argumentsJson: string;
  resultSummary: string;
  isSuccess: boolean;
  errorCode: string | null;
  durationMs: number;
};

export type AssistantMessageDetail = {
  id: string;
  conversationId: string;
  userId: string;
  maskedEmail: string | null;
  question: string | null;
  questionAt: string | null;
  answer: string;
  answeredAt: string;
  status: string;
  errorCode: string | null;
  toolCalls: AssistantMessageToolCall[];
  model: string | null;
  promptVersion: number | null;
  inputTokens: number;
  outputTokens: number;
  cacheCreationInputTokens: number;
  cacheReadInputTokens: number;
  costUsd: number | null;
  latencyMs: number;
  iterations: number;
  feedback: {
    rating: "up" | "down";
    reason: string | null;
    comment: string | null;
    createdAt: string;
    updatedAt: string;
  } | null;
};

// Lista paginada com os filtros combinados (qualquer papel).
export async function getAssistantMessages(
  filters: AssistantMessageFilters,
  page: number,
  pageSize = 20,
): Promise<AssistantMessagePage> {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  for (const [key, value] of Object.entries(filters)) {
    if (value) params.set(key, value);
  }
  return request<AssistantMessagePage>(`/api/admin/assistant/messages?${params.toString()}`);
}

// Detalhe com o conteúdo (Operator ou Admin; 403 para Viewer). Cada abertura gera auditoria.
export async function getAssistantMessage(id: string): Promise<AssistantMessageDetail> {
  return request<AssistantMessageDetail>(`/api/admin/assistant/messages/${encodeURIComponent(id)}`);
}

// ── Auth ──────────────────────────────────────────────────────────────────────

export async function login(username: string, password: string): Promise<{ accessToken: string; expiresAtUtc: string }> {
  const response = await fetch(`${API_URL}${resolvePath("/api/auth/login")}`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
    },
    body: JSON.stringify({ username, password }),
  });

  if (!response.ok) {
    const text = await response.text();
    throw new Error(text || "Invalid credentials");
  }

  return response.json() as Promise<{ accessToken: string; expiresAtUtc: string }>;
}
