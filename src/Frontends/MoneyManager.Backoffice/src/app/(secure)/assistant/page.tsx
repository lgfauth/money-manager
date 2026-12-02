"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import {
  CostChart,
  PromptSatisfactionChart,
  QuestionsChart,
  SatisfactionChart,
  shortDate,
} from "@/components/assistant/assistant-charts";
import {
  getAssistantMetrics,
  getAssistantToolMetrics,
  type AssistantKpis,
  type AssistantMetrics,
  type AssistantMetricsGranularity,
  type AssistantMetricsPeriod,
  type AssistantToolMetricsResponse,
} from "@/lib/admin-api";

type Preset = 7 | 30 | 90 | "custom";

const PRESETS: { value: Preset; label: string }[] = [
  { value: 7, label: "7 dias" },
  { value: 30, label: "30 dias" },
  { value: 90, label: "90 dias" },
  { value: "custom", label: "Personalizado" },
];

const REASON_LABELS: Record<string, string> = {
  wrong: "Resposta errada",
  misunderstood: "Não entendeu",
  slow: "Demorou",
  other: "Outro",
};

// Hoje em Brasília, no formato AAAA-MM-DD
function todayInBrasilia(): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "America/Sao_Paulo" }).format(new Date());
}

function addDays(date: string, days: number): string {
  const value = new Date(`${date}T00:00:00Z`);
  value.setUTCDate(value.getUTCDate() + days);
  return value.toISOString().slice(0, 10);
}

function presetPeriod(days: number): AssistantMetricsPeriod {
  const to = todayInBrasilia();
  return { from: addDays(to, -(days - 1)), to };
}

function formatPercent(value: number | null): string {
  return value === null ? "—" : `${(value * 100).toLocaleString("pt-BR", { maximumFractionDigits: 1 })}%`;
}

function formatUsd(value: number | null, digits = 4): string {
  return value === null ? "—" : `US$ ${value.toLocaleString("pt-BR", { minimumFractionDigits: digits, maximumFractionDigits: digits })}`;
}

function formatMs(value: number | null): string {
  return value === null ? "—" : `${Math.round(value).toLocaleString("pt-BR")} ms`;
}

function formatNumber(value: number | null, digits = 0): string {
  return value === null ? "—" : value.toLocaleString("pt-BR", { maximumFractionDigits: digits });
}

function formatDateTime(value: string): string {
  return new Date(value).toLocaleString("pt-BR", { timeZone: "America/Sao_Paulo", dateStyle: "short", timeStyle: "short" });
}

function describeError(requestError: unknown): string {
  if (!(requestError instanceof Error)) return "Erro ao carregar as métricas do assistente";
  try {
    const body = JSON.parse(requestError.message) as { message?: string; errors?: string[] };
    return body.errors?.join(" ") || body.message || requestError.message;
  } catch {
    return requestError.message || "Erro ao carregar as métricas do assistente";
  }
}

type KpiDefinition = {
  label: string;
  value: (kpis: AssistantKpis) => number | null;
  format: (value: number | null) => string;
  // Taxas comparam em pontos percentuais; os demais, em variação percentual
  isRate?: boolean;
  // Direção em que a variação é boa (custo e erro subindo é ruim); sem direção, a variação fica neutra
  goodWhen?: "up" | "down";
};

const KPIS: KpiDefinition[] = [
  { label: "Perguntas", value: (k) => k.questions, format: (v) => formatNumber(v), goodWhen: "up" },
  { label: "Usuários ativos", value: (k) => k.activeUsers, format: (v) => formatNumber(v), goodWhen: "up" },
  { label: "Satisfação (👍)", value: (k) => k.satisfaction, format: formatPercent, isRate: true, goodWhen: "up" },
  { label: "Respostas avaliadas", value: (k) => k.ratedRate, format: formatPercent, isRate: true, goodWhen: "up" },
  { label: "Taxa de erro", value: (k) => k.errorRate, format: formatPercent, isRate: true, goodWhen: "down" },
  { label: "Latência p50", value: (k) => k.latencyP50Ms, format: formatMs, goodWhen: "down" },
  { label: "Latência p95", value: (k) => k.latencyP95Ms, format: formatMs, goodWhen: "down" },
  { label: "Custo total", value: (k) => k.totalCostUsd, format: (v) => formatUsd(v), goodWhen: "down" },
  { label: "Custo médio por pergunta", value: (k) => k.averageCostUsd, format: (v) => formatUsd(v), goodWhen: "down" },
  { label: "Iterações médias", value: (k) => k.averageIterations, format: (v) => formatNumber(v, 2), goodWhen: "down" },
];

function Delta({ definition, current, previous }: { definition: KpiDefinition; current: number | null; previous: number | null }) {
  if (current === null || previous === null) {
    return <span className="kpi-delta">Período anterior: {definition.format(previous)}</span>;
  }

  const difference = current - previous;
  let text: string;
  if (definition.isRate) {
    text = `${difference >= 0 ? "+" : ""}${(difference * 100).toLocaleString("pt-BR", { maximumFractionDigits: 1 })} p.p.`;
  } else if (previous === 0) {
    text = current === 0 ? "sem variação" : "sem base anterior";
  } else {
    const change = (difference / previous) * 100;
    text = `${change >= 0 ? "+" : ""}${change.toLocaleString("pt-BR", { maximumFractionDigits: 1 })}%`;
  }

  const tone = difference === 0 || !definition.goodWhen
    ? ""
    : (difference > 0) === (definition.goodWhen === "up") ? "good" : "bad";

  return (
    <span className={`kpi-delta ${tone}`} title={`Período anterior: ${definition.format(previous)}`}>
      {text} vs. período anterior
    </span>
  );
}

export default function AssistantDashboardPage() {
  const [preset, setPreset] = useState<Preset>(30);
  const [period, setPeriod] = useState<AssistantMetricsPeriod>(() => presetPeriod(30));
  const [customFrom, setCustomFrom] = useState(period.from);
  const [customTo, setCustomTo] = useState(period.to);
  const [granularity, setGranularity] = useState<AssistantMetricsGranularity>("day");
  const [metrics, setMetrics] = useState<AssistantMetrics | null>(null);
  const [tools, setTools] = useState<AssistantToolMetricsResponse | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Recarrega quando o período ou o agrupamento mudam; descarta respostas de pedidos antigos
  useEffect(() => {
    let cancelled = false;

    Promise.all([getAssistantMetrics(period, granularity), getAssistantToolMetrics(period)])
      .then(([loadedMetrics, loadedTools]) => {
        if (cancelled) return;
        setMetrics(loadedMetrics);
        setTools(loadedTools);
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
  }, [period, granularity]);

  function choosePreset(value: Preset) {
    setPreset(value);
    if (value !== "custom") {
      setIsLoading(true);
      setPeriod(presetPeriod(value));
    }
  }

  function applyCustom(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!customFrom || !customTo) return;
    setIsLoading(true);
    setPeriod({ from: customFrom, to: customTo });
  }

  return (
    <section className="stack">
      <article className="card stack">
        <div>
          <h2>Dashboard do assistente</h2>
          <p className="muted">
            Datas no horário de Brasília. Cada indicador é comparado com o período anterior de mesmo tamanho.
          </p>
        </div>

        <div className="period-filter">
          <div className="actions" role="group" aria-label="Período">
            {PRESETS.map((item) => (
              <button
                key={item.label}
                type="button"
                className={`btn ${preset === item.value ? "btn-selected" : ""}`}
                aria-pressed={preset === item.value}
                onClick={() => choosePreset(item.value)}
              >
                {item.label}
              </button>
            ))}
          </div>

          <label className="field">
            Agrupar
            <select
              value={granularity}
              onChange={(event) => {
                setIsLoading(true);
                setGranularity(event.target.value as AssistantMetricsGranularity);
              }}
            >
              <option value="day">Por dia</option>
              <option value="week">Por semana</option>
            </select>
          </label>
        </div>

        {preset === "custom" && (
          <form className="period-filter" onSubmit={applyCustom}>
            <label className="field">
              De
              <input type="date" value={customFrom} max={customTo} onChange={(event) => setCustomFrom(event.target.value)} required />
            </label>
            <label className="field">
              Até
              <input type="date" value={customTo} min={customFrom} onChange={(event) => setCustomTo(event.target.value)} required />
            </label>
            <button className="btn btn-primary" type="submit">
              Aplicar
            </button>
          </form>
        )}

        {metrics && (
          <p className="muted">
            {shortDate(metrics.period.from)} a {shortDate(metrics.period.to)} · anterior: {shortDate(metrics.previousPeriod.from)} a{" "}
            {shortDate(metrics.previousPeriod.to)}
            {isLoading && " · atualizando..."}
          </p>
        )}
        {error && <p className="error">{error}</p>}
      </article>

      {!metrics && isLoading && (
        <article className="card">
          <p className="muted">Carregando...</p>
        </article>
      )}

      {metrics && (
        <>
          {metrics.alerts.map((alert) => (
            <div key={alert.code} className="alert" role="alert">
              <strong>{alert.code === "cost_cap_reached" ? "Teto de custo" : "Taxa de erro"}:</strong> {alert.message}
            </div>
          ))}

          {metrics.isTruncated && (
            <p className="error">O período tem mensagens demais e os números estão incompletos. Escolha um período menor.</p>
          )}

          <article className="card stack">
            <p className="muted">
              Gasto do mês: {formatUsd(metrics.status.monthCostUsd, 2)} de {formatUsd(metrics.status.monthlyCostCapUsd, 2)} ·
              hoje: {metrics.status.todayQuestions} perguntas, {metrics.status.todayErrors} com erro (alerta acima de{" "}
              {metrics.status.errorAlertThresholdPercent}% a partir de 5 perguntas)
            </p>
            <div className="kpi-grid">
              {KPIS.map((definition) => (
                <div key={definition.label} className="kpi">
                  <span className="kpi-label">{definition.label}</span>
                  <span className="kpi-value">{definition.format(definition.value(metrics.current))}</span>
                  <Delta definition={definition} current={definition.value(metrics.current)} previous={definition.value(metrics.previous)} />
                </div>
              ))}
            </div>
          </article>

          <div className="chart-grid">
            <article className="card">
              <h2>Perguntas e usuários ativos</h2>
              <QuestionsChart series={metrics.series} />
            </article>
            <article className="card">
              <h2>Satisfação</h2>
              <SatisfactionChart series={metrics.series} />
            </article>
            <article className="card">
              <h2>Satisfação por versão do prompt</h2>
              {metrics.byPromptVersion.length === 0 ? (
                <p className="muted">Nenhuma resposta no período.</p>
              ) : (
                <PromptSatisfactionChart versions={metrics.byPromptVersion} />
              )}
            </article>
            <article className="card">
              <h2>Custo</h2>
              <CostChart series={metrics.series} />
            </article>
          </div>

          <article className="card">
            <h2>Ferramentas</h2>
            {!tools || tools.tools.length === 0 ? (
              <p className="muted">Nenhuma ferramenta chamada no período.</p>
            ) : (
              <div className="table-wrap">
                <table className="audit-table">
                  <thead>
                    <tr>
                      <th>Ferramenta</th>
                      <th>Chamadas</th>
                      <th>Taxa de erro</th>
                      <th>Duração média</th>
                      <th>Respostas</th>
                      <th>Satisfação</th>
                    </tr>
                  </thead>
                  <tbody>
                    {tools.tools.map((tool) => (
                      <tr key={tool.toolName}>
                        <td className="code-inline">{tool.toolName}</td>
                        <td>{tool.calls}</td>
                        <td>{formatPercent(tool.errorRate)}</td>
                        <td>{formatMs(tool.averageDurationMs)}</td>
                        <td>{tool.answers}</td>
                        <td>
                          {formatPercent(tool.satisfaction)}
                          {tool.thumbsUp + tool.thumbsDown > 0 && (
                            <span className="muted"> ({tool.thumbsUp} 👍 / {tool.thumbsDown} 👎)</span>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </article>

          <article className="card">
            <h2>Últimos 👎 com comentário</h2>
            {metrics.recentNegativeFeedback.length === 0 ? (
              <p className="muted">Nenhum 👎 com comentário no período.</p>
            ) : (
              <div className="table-wrap">
                <table className="audit-table">
                  <thead>
                    <tr>
                      <th>Avaliado em</th>
                      <th>Motivo</th>
                      <th>Comentário</th>
                      <th>Prompt</th>
                      <th>Mensagem</th>
                    </tr>
                  </thead>
                  <tbody>
                    {metrics.recentNegativeFeedback.map((item) => (
                      <tr key={item.messageId}>
                        <td>{formatDateTime(item.ratedAt)}</td>
                        <td>{item.reason ? REASON_LABELS[item.reason] ?? item.reason : "—"}</td>
                        <td>{item.comment}</td>
                        <td>{item.promptVersion === null ? "—" : `v${item.promptVersion}`}</td>
                        <td>
                          <Link className="link" href={`/assistant/conversations/${item.messageId}`}>
                            Abrir detalhe
                          </Link>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </article>
        </>
      )}
    </section>
  );
}
