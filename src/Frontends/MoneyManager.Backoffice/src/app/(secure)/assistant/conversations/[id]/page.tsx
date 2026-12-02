"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { AdminApiError, getAssistantMessage, type AssistantMessageDetail } from "@/lib/admin-api";

const REASON_LABELS: Record<string, string> = {
  wrong: "Resposta errada",
  misunderstood: "Não entendeu",
  slow: "Demorou",
  other: "Outro",
};

function formatDateTime(value: string): string {
  return new Date(value).toLocaleString("pt-BR", { timeZone: "America/Sao_Paulo", dateStyle: "short", timeStyle: "medium" });
}

// Argumentos gravados em JSON compacto; mostra indentado quando dá para ler
function prettyJson(value: string): string {
  try {
    return JSON.stringify(JSON.parse(value), null, 2);
  } catch {
    return value;
  }
}

function describeError(requestError: unknown): string {
  if (requestError instanceof AdminApiError && requestError.status === 403) {
    return "Seu papel permite apenas a lista. O conteúdo das conversas exige o papel Operator.";
  }
  if (requestError instanceof AdminApiError && requestError.status === 404) {
    return "Mensagem não encontrada.";
  }
  return requestError instanceof Error && requestError.message ? requestError.message : "Erro ao abrir a mensagem";
}

export default function AssistantMessageDetailPage() {
  const params = useParams<{ id: string }>();
  const id = params.id;
  const [detail, setDetail] = useState<AssistantMessageDetail | null>(null);
  const [error, setError] = useState<string | null>(null);

  // Cada abertura é registrada na auditoria pela API
  useEffect(() => {
    let cancelled = false;

    getAssistantMessage(id)
      .then((loaded) => {
        if (!cancelled) setDetail(loaded);
      })
      .catch((requestError: unknown) => {
        if (!cancelled) setError(describeError(requestError));
      });

    return () => {
      cancelled = true;
    };
  }, [id]);

  return (
    <section className="stack">
      <div>
        <Link className="link" href="/assistant/conversations">
          ← Voltar às conversas
        </Link>
      </div>

      {error && (
        <article className="card">
          <p className="error">{error}</p>
        </article>
      )}
      {!detail && !error && (
        <article className="card">
          <p className="muted">Carregando...</p>
        </article>
      )}

      {detail && (
        <>
          <article className="card stack">
            <h2>Mensagem {detail.id}</h2>
            <p className="muted">
              Abrir este conteúdo fica registrado na auditoria. Não copie dados do usuário para fora do Backoffice.
            </p>
            <div className="detail-grid">
              <span className="muted">Usuário</span>
              <span>
                <span className="code-inline">{detail.userId}</span> · {detail.maskedEmail ?? "usuário excluído"}
              </span>
              <span className="muted">Conversa</span>
              <span className="code-inline">{detail.conversationId}</span>
              <span className="muted">Status</span>
              <span>
                {detail.status}
                {detail.errorCode && <span className="code-inline"> ({detail.errorCode})</span>}
              </span>
              <span className="muted">Modelo e prompt</span>
              <span>
                {detail.model ?? "—"} · {detail.promptVersion === null ? "sem versão" : `versão ${detail.promptVersion}`}
              </span>
              <span className="muted">Tokens</span>
              <span>
                entrada {detail.inputTokens.toLocaleString("pt-BR")} · saída {detail.outputTokens.toLocaleString("pt-BR")} · cache lido{" "}
                {detail.cacheReadInputTokens.toLocaleString("pt-BR")} · cache gravado {detail.cacheCreationInputTokens.toLocaleString("pt-BR")}
              </span>
              <span className="muted">Custo, latência e voltas</span>
              <span>
                {detail.costUsd === null
                  ? "—"
                  : `US$ ${detail.costUsd.toLocaleString("pt-BR", { minimumFractionDigits: 4, maximumFractionDigits: 6 })}`}{" "}
                · {detail.latencyMs.toLocaleString("pt-BR")} ms · {detail.iterations} voltas
              </span>
            </div>
          </article>

          <article className="card stack">
            <h2>Pergunta</h2>
            {detail.questionAt && <p className="muted">{formatDateTime(detail.questionAt)}</p>}
            <div className="result-box">
              <pre>{detail.question ?? "Pergunta não encontrada."}</pre>
            </div>
          </article>

          <article className="card stack">
            <h2>Chamadas de ferramenta ({detail.toolCalls.length})</h2>
            {detail.toolCalls.length === 0 && <p className="muted">Nenhuma ferramenta chamada.</p>}
            {detail.toolCalls.map((call, index) => (
              <div key={`${call.name}-${index}`} className="result-box stack">
                <div>
                  <strong className="code-inline">{call.name}</strong>{" "}
                  <span className={`status-pill ${call.isSuccess ? "success" : "failure"}`}>{call.isSuccess ? "ok" : "erro"}</span>{" "}
                  <span className="muted">{call.durationMs.toLocaleString("pt-BR")} ms</span>
                  {call.errorCode && <span className="code-inline"> · {call.errorCode}</span>}
                </div>
                <div>
                  <span className="muted">Argumentos</span>
                  <pre>{prettyJson(call.argumentsJson)}</pre>
                </div>
                <div>
                  <span className="muted">Resumo do resultado</span>
                  <pre>{call.resultSummary || "—"}</pre>
                </div>
              </div>
            ))}
          </article>

          <article className="card stack">
            <h2>Resposta</h2>
            <p className="muted">{formatDateTime(detail.answeredAt)}</p>
            <div className="result-box">
              <pre>{detail.answer}</pre>
            </div>
          </article>

          <article className="card stack">
            <h2>Avaliação</h2>
            {!detail.feedback && <p className="muted">Sem avaliação.</p>}
            {detail.feedback && (
              <div className="detail-grid">
                <span className="muted">Avaliação</span>
                <span>{detail.feedback.rating === "up" ? "👍" : "👎"}</span>
                <span className="muted">Motivo</span>
                <span>{detail.feedback.reason ? REASON_LABELS[detail.feedback.reason] ?? detail.feedback.reason : "—"}</span>
                <span className="muted">Comentário</span>
                <span>{detail.feedback.comment || "—"}</span>
                <span className="muted">Avaliada em</span>
                <span>{formatDateTime(detail.feedback.updatedAt)}</span>
              </div>
            )}
          </article>
        </>
      )}
    </section>
  );
}
