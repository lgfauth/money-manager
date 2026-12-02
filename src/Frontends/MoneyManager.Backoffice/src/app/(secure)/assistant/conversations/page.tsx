"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import {
  getAssistantMessages,
  type AssistantMessageFilters,
  type AssistantMessagePage,
  type AssistantMessageRatingFilter,
  type AssistantMessageStatusFilter,
} from "@/lib/admin-api";

const PAGE_SIZE = 20;

// Ferramentas do assistente, para sugerir no filtro (o campo aceita qualquer nome)
const KNOWN_TOOLS = [
  "buscar_transacoes",
  "resumo_por_categoria",
  "saldo_contas",
  "comparar_periodos",
  "fatura_cartao",
  "listar_categorias",
  "detectar_recorrencias",
];

const STATUS_LABELS: Record<string, string> = {
  Ok: "Respondida",
  Refused: "Recusada",
  Error: "Erro",
  Timeout: "Tempo esgotado",
};

const EMPTY_FILTERS: AssistantMessageFilters = {};

function formatDateTime(value: string): string {
  return new Date(value).toLocaleString("pt-BR", { timeZone: "America/Sao_Paulo", dateStyle: "short", timeStyle: "short" });
}

function formatUsd(value: number | null): string {
  return value === null ? "—" : `US$ ${value.toLocaleString("pt-BR", { minimumFractionDigits: 4, maximumFractionDigits: 4 })}`;
}

function describeError(requestError: unknown): string {
  if (!(requestError instanceof Error)) return "Erro ao carregar as conversas do assistente";
  try {
    const body = JSON.parse(requestError.message) as { message?: string; errors?: string[] };
    return body.errors?.join(" ") || body.message || requestError.message;
  } catch {
    return requestError.message || "Erro ao carregar as conversas do assistente";
  }
}

export default function AssistantConversationsPage() {
  // Filtros do formulário (rascunho) e os aplicados na consulta
  const [draft, setDraft] = useState<AssistantMessageFilters>(EMPTY_FILTERS);
  const [filters, setFilters] = useState<AssistantMessageFilters>(EMPTY_FILTERS);
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<AssistantMessagePage | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;

    getAssistantMessages(filters, page, PAGE_SIZE)
      .then((loaded) => {
        if (cancelled) return;
        setResult(loaded);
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

  function load(nextFilters: AssistantMessageFilters, nextPage: number) {
    setIsLoading(true);
    setFilters(nextFilters);
    setPage(nextPage);
  }

  function applyFilters(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed: AssistantMessageFilters = {
      ...draft,
      tool: draft.tool?.trim() || undefined,
      userId: draft.userId?.trim() || undefined,
    };
    load(trimmed, 1);
  }

  function clearFilters() {
    setDraft(EMPTY_FILTERS);
    load(EMPTY_FILTERS, 1);
  }

  // Clicar no usuário filtra as respostas dele
  function filterByUser(userId: string) {
    const next = { ...filters, userId };
    setDraft(next);
    load(next, 1);
  }

  return (
    <section className="stack">
      <article className="card stack">
        <div>
          <h2>Conversas do assistente</h2>
          <p className="muted">
            Respostas do assistente, da mais recente para a mais antiga. A lista não mostra o texto das conversas: o
            conteúdo só aparece no detalhe, que exige o papel Operator e fica registrado na auditoria.
          </p>
        </div>

        <form className="form-grid" onSubmit={applyFilters}>
          <div className="filter-grid">
            <label className="field">
              Avaliação
              <select
                value={draft.rating ?? ""}
                onChange={(event) => setDraft({ ...draft, rating: (event.target.value || undefined) as AssistantMessageRatingFilter | undefined })}
              >
                <option value="">Todas</option>
                <option value="up">👍</option>
                <option value="down">👎</option>
                <option value="none">Sem avaliação</option>
              </select>
            </label>
            <label className="field">
              Status
              <select
                value={draft.status ?? ""}
                onChange={(event) => setDraft({ ...draft, status: (event.target.value || undefined) as AssistantMessageStatusFilter | undefined })}
              >
                <option value="">Todos</option>
                {Object.entries(STATUS_LABELS).map(([value, label]) => (
                  <option key={value} value={value}>
                    {label}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              Ferramenta
              <input
                list="assistant-tools"
                value={draft.tool ?? ""}
                placeholder="Qualquer"
                onChange={(event) => setDraft({ ...draft, tool: event.target.value })}
              />
              <datalist id="assistant-tools">
                {KNOWN_TOOLS.map((tool) => (
                  <option key={tool} value={tool} />
                ))}
              </datalist>
            </label>
            <label className="field">
              ID do usuário
              <input
                value={draft.userId ?? ""}
                placeholder="Qualquer"
                onChange={(event) => setDraft({ ...draft, userId: event.target.value })}
              />
            </label>
            <label className="field">
              De
              <input type="date" value={draft.from ?? ""} max={draft.to} onChange={(event) => setDraft({ ...draft, from: event.target.value || undefined })} />
            </label>
            <label className="field">
              Até
              <input type="date" value={draft.to ?? ""} min={draft.from} onChange={(event) => setDraft({ ...draft, to: event.target.value || undefined })} />
            </label>
          </div>
          <div className="actions">
            <button className="btn btn-primary" type="submit" disabled={isLoading}>
              Filtrar
            </button>
            <button className="btn" type="button" disabled={isLoading} onClick={clearFilters}>
              Limpar filtros
            </button>
          </div>
        </form>
        {error && <p className="error">{error}</p>}
      </article>

      <article className="card stack">
        {!result && isLoading && <p className="muted">Carregando...</p>}
        {result && result.items.length === 0 && <p className="muted">Nenhuma resposta com esses filtros.</p>}
        {result && result.items.length > 0 && (
          <>
            <p className="muted">
              {result.totalCount} respostas · página {result.page} de {result.totalPages}
              {isLoading && " · atualizando..."}
            </p>
            <div className="table-wrap">
              <table className="audit-table">
                <thead>
                  <tr>
                    <th>Data</th>
                    <th>Usuário</th>
                    <th>Status</th>
                    <th>Avaliação</th>
                    <th>Ferramentas</th>
                    <th>Custo</th>
                    <th>Latência</th>
                    <th>Prompt</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {result.items.map((item) => (
                    <tr key={item.id}>
                      <td>{formatDateTime(item.createdAt)}</td>
                      <td>
                        <button type="button" className="link-button" title="Filtrar por este usuário" onClick={() => filterByUser(item.userId)}>
                          <span className="code-inline">{item.userId}</span>
                        </button>
                        <div className="muted">{item.maskedEmail ?? "usuário excluído"}</div>
                      </td>
                      <td>
                        <span className={`status-pill ${item.status === "Ok" || item.status === "Refused" ? "success" : "failure"}`}>
                          {STATUS_LABELS[item.status] ?? item.status}
                        </span>
                        {item.errorCode && <div className="muted code-inline">{item.errorCode}</div>}
                      </td>
                      <td>
                        {item.rating === "up" ? "👍" : item.rating === "down" ? "👎" : "—"}
                        {item.feedbackReason && <div className="muted">{item.feedbackReason}</div>}
                      </td>
                      <td className="code-inline">{item.tools.length === 0 ? "—" : item.tools.join(", ")}</td>
                      <td>{formatUsd(item.costUsd)}</td>
                      <td>{item.latencyMs.toLocaleString("pt-BR")} ms</td>
                      <td>{item.promptVersion === null ? "—" : `v${item.promptVersion}`}</td>
                      <td>
                        <Link className="link" href={`/assistant/conversations/${item.id}`}>
                          Abrir
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="actions">
              <button className="btn" type="button" disabled={isLoading || !result.hasPreviousPage} onClick={() => load(filters, page - 1)}>
                Anterior
              </button>
              <button className="btn" type="button" disabled={isLoading || !result.hasNextPage} onClick={() => load(filters, page + 1)}>
                Próxima
              </button>
            </div>
          </>
        )}
      </article>
    </section>
  );
}
