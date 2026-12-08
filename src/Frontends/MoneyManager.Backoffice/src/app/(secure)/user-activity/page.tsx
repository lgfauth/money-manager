"use client";

import { useCallback, useEffect, useState } from "react";
import {
  AdminApiError,
  getUserActivity,
  getUserDeletionInfo,
  requestInactiveAccountDeletion,
} from "@/lib/admin-api";
import type {
  InactiveAccountDeletionInfoDto,
  InactiveAccountDeletionRequestResponseDto,
  UserActivityDeletionRequestStatusDto,
  UserActivityFilters,
  UserActivityItemDto,
  UserActivityListResponseDto,
  UserActivityRange,
} from "@/types/user-activity";

const PAGE_SIZE = 20;
// Com exclusão em andamento na página, a lista é atualizada sozinha até o Worker concluir
const DELETION_POLL_MS = 10_000;
const DAY_MS = 24 * 60 * 60 * 1000;
const TIME_ZONE = "America/Sao_Paulo";

const RANGE_OPTIONS: { value: UserActivityRange; label: string }[] = [
  { value: "all", label: "Todos" },
  { value: "last30", label: "Acesso nos últimos 30 dias" },
  { value: "30to45", label: "30 a 45 dias sem acesso" },
  { value: "45to60", label: "45 a 60 dias sem acesso" },
  { value: "over60", label: "Mais de 60 dias sem acesso" },
  { value: "noRecord", label: "Sem registro" },
  { value: "finalNoticeSent", label: "Aviso final enviado" },
];

const PLATFORM_LABELS: Record<string, string> = {
  Mobile: "Celular",
  Desktop: "Computador",
  Unknown: "Desconhecida",
};

const SUBSCRIPTION_STATUS_LABELS: Record<string, string> = {
  Trial: "Trial",
  Active: "Ativa",
  PastDue: "Em Atraso",
  Expired: "Expirada",
  Cancelled: "Cancelada",
};

const INITIAL_FILTERS: UserActivityFilters = { range: "all" };

function formatDate(value: string): string {
  return new Date(value).toLocaleDateString("pt-BR", { timeZone: TIME_ZONE });
}

function formatDateTime(value: string | null): string {
  return value
    ? new Date(value).toLocaleString("pt-BR", { timeZone: TIME_ZONE, dateStyle: "short", timeStyle: "short" })
    : "—";
}

function formatNumber(value: number | null): string {
  return value === null ? "—" : value.toLocaleString("pt-BR");
}

function formatDaysWithoutAccess(days: number | null): string {
  if (days === null) return "—";
  if (days === 0) return "menos de 1 dia";
  return days === 1 ? "1 dia" : `${days.toLocaleString("pt-BR")} dias`;
}

// Mesmos limites das faixas da API (fechados no lado mais recente), a partir do momento da consulta
function inactivityClass(lastAccessAt: string, queriedAt: number): string {
  const elapsed = queriedAt - new Date(lastAccessAt).getTime();
  if (elapsed <= 30 * DAY_MS) return "success";
  if (elapsed <= 45 * DAY_MS) return "inactive-30";
  if (elapsed <= 60 * DAY_MS) return "inactive-45";
  return "failure";
}

function noRecordLabel(noRecordSince: string | null): string {
  return noRecordSince ? `Sem registro desde ${formatDate(noRecordSince)}` : "Sem registro";
}

function describeError(requestError: unknown, fallback = "Erro ao carregar o uso dos usuários"): string {
  if (!(requestError instanceof Error)) return fallback;
  try {
    const body = JSON.parse(requestError.message) as { message?: string; errors?: string[] };
    return body.errors?.join(" ") || body.message || requestError.message;
  } catch {
    return requestError.message || fallback;
  }
}

type EligibilityView = { label: string; pillClass: string; reason: string };

// Situação para a exclusão por inatividade (especificação 015), com o motivo em português.
// O prazo usa a mesma data do aviso final (horário de Brasília).
function describeEligibility(eligibility: string, deletionEligibleAt: string | null): EligibilityView {
  switch (eligibility) {
    case "Eligible":
      return {
        label: "Pode ser excluída",
        pillClass: "failure",
        reason: deletionEligibleAt ? `prazo terminou em ${formatDate(deletionEligibleAt)}` : "prazo encerrado",
      };
    case "GracePeriodNotOver":
      return {
        label: "Aguardando prazo",
        pillClass: "inactive-45",
        reason: deletionEligibleAt ? `prazo termina em ${formatDate(deletionEligibleAt)}` : "prazo em andamento",
      };
    case "PremiumActive":
      return { label: "Não pode", pillClass: "neutral", reason: "premium em vigor" };
    case "ReturnedAfterNotice":
      return { label: "Não pode", pillClass: "neutral", reason: "voltou a acessar após o aviso final" };
    case "FinalNoticeNotSent":
      return { label: "Não pode", pillClass: "neutral", reason: "aviso final não enviado" };
    case "UserNotFound":
      return { label: "Não pode", pillClass: "neutral", reason: "usuário não encontrado" };
    default:
      return { label: "Desconhecida", pillClass: "neutral", reason: eligibility || "situação não informada" };
  }
}

function EligibilityIndicator({ eligibility, deletionEligibleAt }: { eligibility: string; deletionEligibleAt: string | null }) {
  const view = describeEligibility(eligibility, deletionEligibleAt);
  return (
    <>
      <span className={`status-pill ${view.pillClass}`}>{view.label}</span>
      <div className="muted">{view.reason}</div>
    </>
  );
}

function isDeletionInProgress(request: UserActivityDeletionRequestStatusDto | null): boolean {
  return request?.status === "Pending" || request?.status === "Processing";
}

// Pedido de exclusão mais recente: em andamento, falha (pode pedir de novo), cancelado pela regra ou concluído
function describeDeletionRequest(request: UserActivityDeletionRequestStatusDto): EligibilityView {
  const finishedAt = formatDateTime(request.finishedAt ?? request.requestedAt);
  switch (request.status) {
    case "Pending":
    case "Processing":
      return {
        label: "Exclusão em andamento",
        pillClass: "inactive-30",
        reason: `pedida em ${formatDateTime(request.requestedAt)}`,
      };
    case "Failed":
      return {
        label: "Falha na exclusão",
        pillClass: "failure",
        reason: `em ${finishedAt}${request.errorType ? ` (${request.errorType})` : ""}`,
      };
    case "Cancelled":
      return {
        label: "Exclusão cancelada",
        pillClass: "neutral",
        reason: `em ${finishedAt}: ${
          request.cancelReason ? describeEligibility(request.cancelReason, null).reason : "motivo não informado"
        }`,
      };
    case "Completed":
      return { label: "Exclusão concluída", pillClass: "success", reason: `em ${finishedAt}` };
    default:
      return { label: request.status, pillClass: "neutral", reason: `pedida em ${formatDateTime(request.requestedAt)}` };
  }
}

function DeletionRequestIndicator({ request }: { request: UserActivityDeletionRequestStatusDto }) {
  const view = describeDeletionRequest(request);
  return (
    <div className="deletion-request">
      <span className={`status-pill ${view.pillClass}`}>{view.label}</span>
      <div className="muted">{view.reason}</div>
    </div>
  );
}

function formatBankConnections(info: InactiveAccountDeletionInfoDto): string {
  if (!info.hasActiveBankConnection) return "Nenhuma conexão ativa";
  const count = info.activeBankConnectionCount;
  const connections = count === 1 ? "1 conexão ativa" : `${count.toLocaleString("pt-BR")} conexões ativas`;
  return `${connections} — a exclusão tenta revogar o consentimento no banco`;
}

type DeletionInfoState =
  | { status: "loading" }
  | { status: "error"; message: string }
  | { status: "loaded"; info: InactiveAccountDeletionInfoDto };

const REASON_MIN_LENGTH = 10;
const REASON_MAX_LENGTH = 500;

// Mesma comparação da API: sem diferenciar maiúsculas e sem os espaços das pontas
function emailMatches(typed: string, email: string): boolean {
  return typed.trim().toLowerCase() === email.trim().toLowerCase();
}

function describeRequestError(requestError: unknown): string {
  if (requestError instanceof AdminApiError) {
    if (requestError.status === 403) return "Somente Admin pode excluir contas. Seu papel permite consultar os dados.";
    if (requestError.status === 404) return "Usuário não encontrado. A conta pode ter sido excluída; atualize a lista.";
  }
  return describeError(requestError, "Erro ao pedir a exclusão");
}

// Por que o botão de excluir está desabilitado; nulo quando a exclusão pode ser pedida
function deletionBlockedReason(info: InactiveAccountDeletionInfoDto, item: UserActivityItemDto): string | null {
  if (isDeletionInProgress(item.deletionRequestStatus)) return "Já há uma exclusão em andamento para esta conta.";
  if (info.eligibility === "Eligible") return null;
  return `Não pode ser excluída: ${describeEligibility(info.eligibility, info.deletionEligibleAt).reason}.`;
}

function DeletionCounts({ info }: { info: InactiveAccountDeletionInfoDto }) {
  return (
    <>
      <div className="table-wrap">
        <table className="audit-table">
          <thead>
            <tr>
              <th>Coleção</th>
              <th className="numeric">Documentos</th>
            </tr>
          </thead>
          <tbody>
            {info.collections.map((collection) => (
              <tr key={collection.collectionName}>
                <td className="code-inline">{collection.collectionName}</td>
                <td className="numeric">{collection.count.toLocaleString("pt-BR")}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th>Total</th>
              <th className="numeric">{info.totalDocuments.toLocaleString("pt-BR")}</th>
            </tr>
          </tfoot>
        </table>
      </div>
      <p className="muted">
        Contagens feitas agora, no banco, na ordem em que os dados são apagados. O cadastro do usuário não entra no
        total.
      </p>
    </>
  );
}

// Detalhe da exclusão: as contagens são feitas no banco e só são buscadas quando o detalhe abre.
// "Excluir conta" leva à confirmação, que exige o e-mail do usuário e o motivo.
function DeletionDetailModal({
  item,
  onClose,
  onRequested,
}: {
  item: UserActivityItemDto;
  onClose: () => void;
  onRequested: (item: UserActivityItemDto, response: InactiveAccountDeletionRequestResponseDto) => void;
}) {
  const [state, setState] = useState<DeletionInfoState>({ status: "loading" });
  const [attempt, setAttempt] = useState(0);
  const [isConfirming, setIsConfirming] = useState(false);
  const [confirmEmail, setConfirmEmail] = useState("");
  const [reason, setReason] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;

    getUserDeletionInfo(item.userId)
      .then((info) => {
        if (!cancelled) setState({ status: "loaded", info });
      })
      .catch((requestError: unknown) => {
        if (cancelled) return;
        const message =
          requestError instanceof AdminApiError && requestError.status === 404
            ? "Usuário não encontrado. A conta pode ter sido excluída; atualize a lista."
            : describeError(requestError, "Erro ao carregar os dados do usuário");
        setState({ status: "error", message });
      });

    return () => {
      cancelled = true;
    };
  }, [item.userId, attempt]);

  // Não fecha no meio do envio, para o resultado do pedido não se perder
  const closeIfIdle = useCallback(() => {
    if (!isSubmitting) onClose();
  }, [isSubmitting, onClose]);

  useEffect(() => {
    function closeOnEscape(event: KeyboardEvent) {
      if (event.key === "Escape") closeIfIdle();
    }

    window.addEventListener("keydown", closeOnEscape);
    return () => window.removeEventListener("keydown", closeOnEscape);
  }, [closeIfIdle]);

  function retry() {
    setState({ status: "loading" });
    setAttempt((current) => current + 1);
  }

  function startConfirmation() {
    setConfirmEmail("");
    setReason("");
    setSubmitError(null);
    setIsConfirming(true);
  }

  const trimmedReason = reason.trim();
  const isEmailConfirmed = emailMatches(confirmEmail, item.email);
  const isReasonValid = trimmedReason.length >= REASON_MIN_LENGTH && trimmedReason.length <= REASON_MAX_LENGTH;
  const canSubmit = isEmailConfirmed && isReasonValid && !isSubmitting;

  async function submitDeletion(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!canSubmit) return;

    setIsSubmitting(true);
    setSubmitError(null);
    try {
      const response = await requestInactiveAccountDeletion(item.userId, {
        confirmEmail: confirmEmail.trim(),
        reason: trimmedReason,
      });
      onRequested(item, response);
    } catch (requestError: unknown) {
      setSubmitError(describeRequestError(requestError));
      setIsSubmitting(false);
    }
  }

  const blockedReason = state.status === "loaded" ? deletionBlockedReason(state.info, item) : null;
  const deleteLabel = item.deletionRequestStatus?.status === "Failed" ? "Pedir a exclusão de novo" : "Excluir conta";

  return (
    <div className="modal-overlay" onClick={closeIfIdle}>
      <div
        className="modal modal-wide card stack"
        role="dialog"
        aria-modal="true"
        aria-labelledby="deletion-detail-title"
        onClick={(event) => event.stopPropagation()}
      >
        <div>
          <h2 id="deletion-detail-title">
            {isConfirming ? "Excluir conta de " : "Dados de "}
            {item.displayName || item.email}
          </h2>
          <p className="muted code-inline">{item.email}</p>
        </div>

        {state.status === "loading" && <p className="muted">Contando os dados do usuário...</p>}

        {state.status === "error" && (
          <>
            <p className="error">{state.message}</p>
            <div className="actions">
              <button className="btn" type="button" onClick={retry}>
                Tentar novamente
              </button>
            </div>
          </>
        )}

        {state.status === "loaded" && !isConfirming && (
          <>
            <div className="detail-grid">
              <span className="muted">Exclusão</span>
              <div>
                {item.deletionRequestStatus && <DeletionRequestIndicator request={item.deletionRequestStatus} />}
                <EligibilityIndicator
                  eligibility={state.info.eligibility}
                  deletionEligibleAt={state.info.deletionEligibleAt}
                />
              </div>
              <span className="muted">Conexão bancária</span>
              <span>{formatBankConnections(state.info)}</span>
              <span className="muted">Total de documentos</span>
              <strong>{state.info.totalDocuments.toLocaleString("pt-BR")}</strong>
            </div>

            <DeletionCounts info={state.info} />

            {blockedReason && <p className="muted">{blockedReason}</p>}
            <div className="actions modal-actions">
              <button className="btn" type="button" onClick={onClose}>
                Fechar
              </button>
              <button className="btn btn-danger" type="button" disabled={blockedReason !== null} onClick={startConfirmation}>
                {deleteLabel}
              </button>
            </div>
          </>
        )}

        {state.status === "loaded" && isConfirming && (
          <form className="form-grid" onSubmit={submitDeletion}>
            <div className="alert" role="alert">
              Esta ação é irreversível. A conta e todos os dados do usuário são apagados definitivamente, e o usuário
              recebe um e-mail avisando da exclusão.
            </div>
            <div className="detail-grid">
              <span className="muted">Dados apagados</span>
              <span>
                {state.info.totalDocuments.toLocaleString("pt-BR")} documentos, além do cadastro
              </span>
              <span className="muted">Conexão bancária</span>
              <span>{formatBankConnections(state.info)}</span>
            </div>

            <label className="field">
              Digite o e-mail do usuário para confirmar
              <input
                type="email"
                value={confirmEmail}
                autoComplete="off"
                spellCheck={false}
                disabled={isSubmitting}
                onChange={(event) => setConfirmEmail(event.target.value)}
              />
              {confirmEmail.trim() !== "" && !isEmailConfirmed && (
                <span className="muted">O e-mail não confere com o do usuário.</span>
              )}
            </label>
            <label className="field">
              Motivo (fica registrado na auditoria)
              <textarea
                value={reason}
                maxLength={REASON_MAX_LENGTH}
                disabled={isSubmitting}
                onChange={(event) => setReason(event.target.value)}
              />
              <span className="muted">
                {trimmedReason.length.toLocaleString("pt-BR")}/{REASON_MAX_LENGTH} caracteres (mínimo {REASON_MIN_LENGTH})
              </span>
            </label>

            {submitError && (
              <div className="alert" role="alert">
                {submitError}
              </div>
            )}

            <div className="actions modal-actions">
              <button className="btn" type="button" disabled={isSubmitting} onClick={() => setIsConfirming(false)}>
                Voltar
              </button>
              <button className="btn btn-danger" type="submit" disabled={!canSubmit}>
                {isSubmitting ? "Pedindo a exclusão..." : "Excluir conta definitivamente"}
              </button>
            </div>
          </form>
        )}

        {state.status !== "loaded" && (
          <div className="actions modal-actions">
            <button className="btn" type="button" onClick={onClose}>
              Fechar
            </button>
          </div>
        )}
      </div>
    </div>
  );
}

function SummaryCards({ result }: { result: UserActivityListResponseDto }) {
  const { summary } = result;
  const cards = [
    { label: "Usuários", value: summary.totalUsers },
    { label: "Acessaram nos últimos 7 dias", value: summary.accessedLast7Days },
    { label: "Acessaram nos últimos 30 dias", value: summary.accessedLast30Days },
    { label: "Mais de 45 dias sem acesso", value: summary.withoutAccessOver45Days },
    { label: "Mais de 60 dias sem acesso", value: summary.withoutAccessOver60Days },
    { label: noRecordLabel(result.noRecordSince), value: summary.withoutRecord },
  ];

  return (
    <div className="kpi-grid">
      {cards.map((card) => (
        <div key={card.label} className="kpi">
          <span className="kpi-label">{card.label}</span>
          <span className="kpi-value">{card.value.toLocaleString("pt-BR")}</span>
        </div>
      ))}
    </div>
  );
}

function UserActivityRow({
  item,
  noRecordSince,
  queriedAt,
  onOpenDetail,
}: {
  item: UserActivityItemDto;
  noRecordSince: string | null;
  queriedAt: number;
  onOpenDetail: (item: UserActivityItemDto) => void;
}) {
  return (
    <tr className={item.hasPresence ? undefined : "row-no-record"}>
      <td>{item.displayName || "—"}</td>
      <td className="code-inline">{item.email}</td>
      <td>{formatDate(item.userCreatedAt)}</td>
      <td>
        <span className={`status-pill plan-${item.plan.toLowerCase()}`}>{item.plan}</span>
        <div className="muted">{SUBSCRIPTION_STATUS_LABELS[item.subscriptionStatus] ?? item.subscriptionStatus}</div>
      </td>
      {item.hasPresence && item.lastAccessAt ? (
        <>
          <td>{formatNumber(item.loginCount)}</td>
          <td>{formatNumber(item.activeDaysCount)}</td>
          <td>{formatDateTime(item.lastLoginAt)}</td>
          <td>{formatDateTime(item.lastAccessAt)}</td>
          <td>
            <span className={`status-pill ${inactivityClass(item.lastAccessAt, queriedAt)}`}>
              {formatDaysWithoutAccess(item.daysWithoutAccess)}
            </span>
          </td>
          <td>{item.lastPlatform ? (PLATFORM_LABELS[item.lastPlatform] ?? item.lastPlatform) : "—"}</td>
        </>
      ) : (
        // Sem presença não é "inativo": as colunas de uso viram uma única célula identificada
        <td colSpan={6}>
          <span className="status-pill no-record">{noRecordLabel(noRecordSince)}</span>
        </td>
      )}
      {/* Avisos de ausência valem também para quem não tem presença (referência do ciclo) */}
      <td>
        {formatDateTime(item.reminderSentAt)}
        {item.inactivityRemindersDisabledAt && (
          <div className="muted">Desativados em {formatDate(item.inactivityRemindersDisabledAt)}</div>
        )}
      </td>
      <td>{formatDateTime(item.finalNoticeSentAt)}</td>
      <td className="deletion-cell">
        {item.deletionRequestStatus && <DeletionRequestIndicator request={item.deletionRequestStatus} />}
        {/* Em andamento, a situação pela regra não muda nada: só o pedido aparece */}
        {!isDeletionInProgress(item.deletionRequestStatus) && (
          <EligibilityIndicator eligibility={item.deletionEligibility} deletionEligibleAt={item.deletionEligibleAt} />
        )}
        <button className="btn btn-small" type="button" onClick={() => onOpenDetail(item)}>
          Ver dados
        </button>
      </td>
    </tr>
  );
}

export default function UserActivityPage() {
  // Busca do formulário (rascunho) e os filtros aplicados na consulta
  const [draftSearch, setDraftSearch] = useState("");
  const [filters, setFilters] = useState<UserActivityFilters>(INITIAL_FILTERS);
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<UserActivityListResponseDto | null>(null);
  // Momento da resposta, para colorir o tempo sem acesso com os mesmos limites da API
  const [queriedAt, setQueriedAt] = useState(0);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  // Usuário com o detalhe da exclusão aberto
  const [detailItem, setDetailItem] = useState<UserActivityItemDto | null>(null);
  // Recarrega a página atual sem mudar os filtros (depois de um pedido de exclusão e enquanto houver um em andamento)
  const [refreshKey, setRefreshKey] = useState(0);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;

    getUserActivity(filters, page, PAGE_SIZE)
      .then((loaded) => {
        if (cancelled) return;
        setResult(loaded);
        setQueriedAt(Date.now());
        setError(null);
      })
      .catch((requestError: unknown) => {
        if (!cancelled) setError(describeError(requestError));
      })
      .finally(() => {
        if (!cancelled) setIsLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [filters, page, refreshKey]);

  const hasDeletionInProgress =
    result?.items.some((item) => isDeletionInProgress(item.deletionRequestStatus)) ?? false;

  // Reagenda a cada resposta; para quando nenhum pedido da página estiver em andamento ou a busca falhar
  useEffect(() => {
    if (!hasDeletionInProgress) return;
    const timer = window.setTimeout(() => setRefreshKey((current) => current + 1), DELETION_POLL_MS);
    return () => window.clearTimeout(timer);
  }, [hasDeletionInProgress, result]);

  const closeDetail = useCallback(() => setDetailItem(null), []);

  const handleDeletionRequested = useCallback(
    (item: UserActivityItemDto, response: InactiveAccountDeletionRequestResponseDto) => {
      const name = item.displayName || item.email;
      setDetailItem(null);
      setNotice(
        response.alreadyQueued
          ? `Já havia uma exclusão em andamento para ${name}. A linha mostra o andamento.`
          : `Exclusão de ${name} pedida. O Worker executa em seguida; a linha mostra o andamento e some ao concluir.`,
      );
      setRefreshKey((current) => current + 1);
    },
    [],
  );

  function load(nextFilters: UserActivityFilters, nextPage: number) {
    setNotice(null);
    setIsLoading(true);
    setFilters(nextFilters);
    setPage(nextPage);
  }

  // Trocar a faixa ou a busca volta para a primeira página
  function changeRange(range: UserActivityRange) {
    load({ ...filters, range }, 1);
  }

  function applySearch(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    load({ ...filters, search: draftSearch.trim() || undefined }, 1);
  }

  function clearFilters() {
    setDraftSearch("");
    load(INITIAL_FILTERS, 1);
  }

  return (
    <section className="stack">
      <article className="card stack">
        <div>
          <h2>Uso dos usuários</h2>
          <p className="muted">
            Logins, dias ativos e último acesso de cada usuário, com quem está há mais tempo sem acesso primeiro.
            Usuários sem registro de presença aparecem no fim da lista. A faixa &quot;Aviso final enviado&quot; ordena pela
            data a partir da qual a conta pode ser excluída. Os avisos de ausência são os do período sem acesso atual.
            A coluna &quot;Exclusão&quot; mostra se a conta já pode ser excluída por inatividade ou por que não pode, e
            o último pedido de exclusão; em &quot;Ver dados&quot;, o volume de dados por coleção e a ação de excluir (só
            Admin). O resumo considera a busca, mas não a faixa. Datas no horário de Brasília.
          </p>
        </div>

        <form className="form-grid" onSubmit={applySearch}>
          <div className="filter-grid">
            <label className="field">
              Faixa
              <select
                value={filters.range}
                disabled={isLoading}
                onChange={(event) => changeRange(event.target.value as UserActivityRange)}
              >
                {RANGE_OPTIONS.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              Nome ou e-mail
              <input
                type="search"
                value={draftSearch}
                maxLength={100}
                placeholder="Qualquer"
                onChange={(event) => setDraftSearch(event.target.value)}
              />
            </label>
          </div>
          <div className="actions">
            <button className="btn btn-primary" type="submit" disabled={isLoading}>
              Buscar
            </button>
            <button className="btn" type="button" disabled={isLoading} onClick={clearFilters}>
              Limpar filtros
            </button>
          </div>
        </form>
        {error && <p className="error">{error}</p>}
        {notice && (
          <p className="notice-success" role="status">
            {notice}
          </p>
        )}
      </article>

      {result && <SummaryCards result={result} />}

      <article className="card stack">
        {!result && isLoading && <p className="muted">Carregando...</p>}
        {!result && !isLoading && error && <p className="muted">Não foi possível carregar a lista.</p>}
        {result && result.items.length === 0 && (
          <p className="muted">
            {result.totalCount > 0 ? "Nenhum usuário nesta página." : "Nenhum usuário com esses filtros."}
            {isLoading && " Atualizando..."}
          </p>
        )}
        {result && result.items.length > 0 && (
          <>
            <p className="muted">
              {result.totalCount.toLocaleString("pt-BR")} usuários · página {result.page} de {result.totalPages}
              {isLoading && " · atualizando..."}
            </p>
            <div className="table-wrap">
              <table className="audit-table user-activity-table">
                <thead>
                  <tr>
                    <th>Nome</th>
                    <th>E-mail</th>
                    <th>Cadastro</th>
                    <th>Plano</th>
                    <th>Logins</th>
                    <th>Dias ativos</th>
                    <th>Último login</th>
                    <th>Último acesso</th>
                    <th>Sem acesso há</th>
                    <th>Plataforma</th>
                    <th>Lembrete</th>
                    <th>Aviso final</th>
                    <th>Exclusão</th>
                  </tr>
                </thead>
                <tbody>
                  {result.items.map((item) => (
                    <UserActivityRow
                      key={item.userId}
                      item={item}
                      noRecordSince={result.noRecordSince}
                      queriedAt={queriedAt}
                      onOpenDetail={setDetailItem}
                    />
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
        {result && (result.hasPreviousPage || result.hasNextPage) && (
          <div className="actions">
            <button className="btn" type="button" disabled={isLoading || !result.hasPreviousPage} onClick={() => load(filters, page - 1)}>
              Anterior
            </button>
            <button className="btn" type="button" disabled={isLoading || !result.hasNextPage} onClick={() => load(filters, page + 1)}>
              Próxima
            </button>
          </div>
        )}
      </article>

      {detailItem && (
        <DeletionDetailModal
          key={detailItem.userId}
          item={detailItem}
          onClose={closeDetail}
          onRequested={handleDeletionRequested}
        />
      )}
    </section>
  );
}
