"use client";

import { useEffect, useState } from "react";
import { getUserActivity } from "@/lib/admin-api";
import type {
  UserActivityFilters,
  UserActivityItemDto,
  UserActivityListResponseDto,
  UserActivityRange,
} from "@/types/user-activity";

const PAGE_SIZE = 20;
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

function formatOptionalDate(value: string | null): string {
  return value ? formatDate(value) : "—";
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

function describeError(requestError: unknown): string {
  if (!(requestError instanceof Error)) return "Erro ao carregar o uso dos usuários";
  try {
    const body = JSON.parse(requestError.message) as { message?: string; errors?: string[] };
    return body.errors?.join(" ") || body.message || requestError.message;
  } catch {
    return requestError.message || "Erro ao carregar o uso dos usuários";
  }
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
}: {
  item: UserActivityItemDto;
  noRecordSince: string | null;
  queriedAt: number;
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
      <td>{formatOptionalDate(item.deletionEligibleAt)}</td>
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
  }, [filters, page]);

  function load(nextFilters: UserActivityFilters, nextPage: number) {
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
            O resumo considera a busca, mas não a faixa. Datas no horário de Brasília.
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
              <table className="audit-table">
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
                    <th>Exclusão a partir de</th>
                  </tr>
                </thead>
                <tbody>
                  {result.items.map((item) => (
                    <UserActivityRow
                      key={item.userId}
                      item={item}
                      noRecordSince={result.noRecordSince}
                      queriedAt={queriedAt}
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
    </section>
  );
}
