"use client";

import { AlertTriangle, CheckCircle2, Info } from "lucide-react";
import { cn } from "@/lib/utils";
import { formatDateOnly } from "@/lib/dates";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import {
  describeStatementImportFiles,
  statementAccountTypeLabels,
  type StatementBalanceComparison,
} from "@/lib/statement-import";
import type {
  AccountStatementImportResponseDto,
  StatementImportAccountResponseDto,
  StatementImportWarningResponseDto,
} from "@/types/statement-import";

interface StatementImportSummaryProps {
  job: AccountStatementImportResponseDto;
  account: Pick<StatementImportAccountResponseDto, "name" | "type" | "color"> | undefined;
}

/** Conta escolhida e dados lidos do extrato: banco, agência, conta, período e saldos. */
export function StatementImportSummary({ job, account }: StatementImportSummaryProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const statement = job.statement;

  const bankLine = [
    statement?.bankName,
    statement?.agency ? `agência ${statement.agency}` : null,
    statement?.accountNumber ? `conta ${statement.accountNumber}` : null,
  ].filter(Boolean);

  const period =
    statement?.periodStart || statement?.periodEnd
      ? `${formatDateOnly(statement?.periodStart)} a ${formatDateOnly(statement?.periodEnd)}`
      : "—";

  const fields: { label: string; value: string; hint?: string }[] = [
    {
      label: "Conta",
      value: account?.name ?? "Conta removida",
      hint: account ? (statementAccountTypeLabels[account.type] ?? account.type) : undefined,
    },
    { label: "Período do extrato", value: period },
    {
      label: "Saldo final do extrato",
      value:
        statement?.closingBalance !== null && statement?.closingBalance !== undefined
          ? formatMonetaryValue(statement.closingBalance)
          : "—",
      hint: statement?.closingBalanceDate
        ? `Em ${formatDateOnly(statement.closingBalanceDate)}`
        : statement?.closingBalance === null || statement?.closingBalance === undefined
          ? "O arquivo não informa o saldo"
          : undefined,
    },
    { label: "Arquivo", value: describeStatementImportFiles(job.sourceType, job.fileCount) },
  ];

  return (
    <section className="space-y-3" aria-label="Resumo do extrato">
      {bankLine.length > 0 && (
        <p className="text-sm text-muted-foreground">Lido do extrato: {bankLine.join(" · ")}</p>
      )}
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        {fields.map((field) => (
          <div key={field.label} className="min-w-0 rounded-xl border bg-card p-4">
            <p className="text-xs text-muted-foreground">{field.label}</p>
            <p className="mt-1 break-words text-base font-semibold sm:text-lg">{field.value}</p>
            {field.hint && <p className="mt-1 text-xs text-muted-foreground">{field.hint}</p>}
          </div>
        ))}
      </div>
    </section>
  );
}

/** Alertas gerais da importação (divergência de saldo na leitura, período já importado…). */
export function StatementImportWarnings({
  warnings,
}: {
  warnings: StatementImportWarningResponseDto[];
}) {
  if (warnings.length === 0) return null;
  const sorted = [...warnings].sort((a, b) => Number(b.isBlocking) - Number(a.isBlocking));

  return (
    <section className="space-y-2" aria-label="Alertas da importação">
      {sorted.map((warning, index) => {
        const Icon = warning.isBlocking ? AlertTriangle : Info;
        return (
          <div
            key={`${warning.code}-${index}`}
            role={warning.isBlocking ? "alert" : "status"}
            className={cn(
              "flex gap-2 rounded-lg border p-3 text-sm",
              warning.isBlocking
                ? "border-expense/30 bg-expense/10 text-expense"
                : "border-amber-500/30 bg-amber-500/10 text-amber-800 dark:text-amber-300"
            )}
          >
            <Icon className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            <p>{warning.message}</p>
          </div>
        );
      })}
    </section>
  );
}

interface StatementBalanceCheckProps {
  comparison: StatementBalanceComparison;
}

/**
 * Comparação do saldo final do extrato com o saldo da conta na mesma data, já somando os
 * lançamentos selecionados. Informativa: nunca impede a importação.
 */
export function StatementBalanceCheck({ comparison }: StatementBalanceCheckProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const dateText = comparison.balanceDate ? ` em ${formatDateOnly(comparison.balanceDate)}` : "";

  return (
    <section
      aria-label="Comparação de saldo"
      className={cn(
        "space-y-3 rounded-xl border p-4",
        comparison.matches ? "border-income/30 bg-income/5" : "border-amber-500/30 bg-amber-500/5"
      )}
    >
      <div className="flex gap-2 text-sm">
        {comparison.matches ? (
          <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-income" aria-hidden />
        ) : (
          <Info className="mt-0.5 h-4 w-4 shrink-0 text-amber-700 dark:text-amber-400" aria-hidden />
        )}
        <p role="status">
          {comparison.matches
            ? `Com os lançamentos selecionados, o saldo da conta${dateText} fica igual ao do extrato.`
            : `Com os lançamentos selecionados, o saldo da conta${dateText} fica diferente do extrato. Isso não impede a importação: confira se falta ou sobra algum lançamento, ou ajuste o saldo da conta depois.`}
        </p>
      </div>
      <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
        <div>
          <dt className="text-muted-foreground">Saldo da conta antes</dt>
          <dd className="font-semibold">{formatMonetaryValue(comparison.accountBalance)}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">Com os selecionados</dt>
          <dd className="font-semibold">{formatMonetaryValue(comparison.projectedBalance)}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">Saldo do extrato</dt>
          <dd className="font-semibold">{formatMonetaryValue(comparison.statementBalance)}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">Diferença</dt>
          <dd
            className={cn(
              "font-semibold",
              !comparison.matches && "text-amber-700 dark:text-amber-400"
            )}
          >
            {formatMonetaryValue(comparison.difference)}
          </dd>
        </div>
      </dl>
    </section>
  );
}
