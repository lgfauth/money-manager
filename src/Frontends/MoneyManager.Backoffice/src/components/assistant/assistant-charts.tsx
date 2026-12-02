"use client";

// Gráficos do Dashboard do assistente. É o único lugar do Backoffice que importa o recharts, e só a
// página /assistant usa este arquivo, para o pacote não entrar no bundle das demais telas.
import {
  Bar,
  BarChart,
  CartesianGrid,
  ComposedChart,
  Legend,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import type { AssistantMetricsPoint, AssistantPromptSatisfaction } from "@/lib/admin-api";

const BRAND = "#0f766e";
const ACCENT = "#2563eb";
const DANGER = "#b91c1c";

// "2026-11-25" → "25/11", sem conversão de fuso (a data já é de Brasília)
export function shortDate(value: string): string {
  const [, month, day] = value.split("-");
  return `${day}/${month}`;
}

function percent(value: number | null): number | null {
  return value === null ? null : Math.round(value * 1000) / 10;
}

function usd(value: number): string {
  return `US$ ${value.toLocaleString("pt-BR", { minimumFractionDigits: 4, maximumFractionDigits: 4 })}`;
}

export function QuestionsChart({ series }: { series: AssistantMetricsPoint[] }) {
  return (
    <div className="chart-box">
      <ResponsiveContainer>
        <ComposedChart data={series} margin={{ top: 8, right: 8, bottom: 0, left: -16 }}>
          <CartesianGrid strokeDasharray="3 3" vertical={false} />
          <XAxis dataKey="date" tickFormatter={shortDate} fontSize={12} />
          <YAxis allowDecimals={false} fontSize={12} />
          <Tooltip labelFormatter={(label) => shortDate(String(label))} />
          <Legend />
          <Bar dataKey="questions" name="Perguntas" fill={BRAND} radius={[4, 4, 0, 0]} />
          <Line dataKey="activeUsers" name="Usuários ativos" stroke={ACCENT} strokeWidth={2} dot={false} type="monotone" />
        </ComposedChart>
      </ResponsiveContainer>
    </div>
  );
}

export function SatisfactionChart({ series }: { series: AssistantMetricsPoint[] }) {
  const data = series.map((point) => ({ date: point.date, satisfaction: percent(point.satisfaction) }));

  return (
    <div className="chart-box">
      <ResponsiveContainer>
        <LineChart data={data} margin={{ top: 8, right: 8, bottom: 0, left: -16 }}>
          <CartesianGrid strokeDasharray="3 3" vertical={false} />
          <XAxis dataKey="date" tickFormatter={shortDate} fontSize={12} />
          <YAxis domain={[0, 100]} unit="%" fontSize={12} />
          <Tooltip
            labelFormatter={(label) => shortDate(String(label))}
            formatter={(value) => [`${Number(value).toLocaleString("pt-BR")}%`, "Satisfação"]}
          />
          {/* Dias sem avaliação ficam sem ponto, em vez de aparecerem como 0% */}
          <Line dataKey="satisfaction" name="Satisfação" stroke={BRAND} strokeWidth={2} type="monotone" connectNulls={false} />
        </LineChart>
      </ResponsiveContainer>
    </div>
  );
}

export function PromptSatisfactionChart({ versions }: { versions: AssistantPromptSatisfaction[] }) {
  const data = versions.map((version) => ({
    label: version.promptVersion === null ? "sem versão" : `v${version.promptVersion}`,
    satisfaction: percent(version.satisfaction),
    answers: version.answers,
  }));

  return (
    <div className="chart-box">
      <ResponsiveContainer>
        <BarChart data={data} margin={{ top: 8, right: 8, bottom: 0, left: -16 }}>
          <CartesianGrid strokeDasharray="3 3" vertical={false} />
          <XAxis dataKey="label" fontSize={12} />
          <YAxis domain={[0, 100]} unit="%" fontSize={12} />
          <Tooltip formatter={(value, name) => (name === "Satisfação" ? `${Number(value).toLocaleString("pt-BR")}%` : value)} />
          <Legend />
          <Bar dataKey="satisfaction" name="Satisfação" fill={BRAND} radius={[4, 4, 0, 0]} />
        </BarChart>
      </ResponsiveContainer>
    </div>
  );
}

export function CostChart({ series }: { series: AssistantMetricsPoint[] }) {
  return (
    <div className="chart-box">
      <ResponsiveContainer>
        <BarChart data={series} margin={{ top: 8, right: 8, bottom: 0, left: 0 }}>
          <CartesianGrid strokeDasharray="3 3" vertical={false} />
          <XAxis dataKey="date" tickFormatter={shortDate} fontSize={12} />
          <YAxis fontSize={12} tickFormatter={(value) => `$${Number(value).toLocaleString("pt-BR")}`} />
          <Tooltip labelFormatter={(label) => shortDate(String(label))} formatter={(value) => [usd(Number(value)), "Custo"]} />
          <Bar dataKey="costUsd" name="Custo" fill={DANGER} radius={[4, 4, 0, 0]} />
        </BarChart>
      </ResponsiveContainer>
    </div>
  );
}
