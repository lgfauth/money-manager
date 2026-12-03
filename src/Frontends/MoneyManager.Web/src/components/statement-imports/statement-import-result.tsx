"use client";

import Link from "next/link";
import { CheckCircle2, ChevronRight } from "lucide-react";
import { cn } from "@/lib/utils";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import { formatDateTime } from "@/lib/invoice-import";
import { accountTransactionsHref } from "@/lib/statement-import";
import type { AccountStatementImportResponseDto } from "@/types/statement-import";

interface StatementImportResultProps {
  job: AccountStatementImportResponseDto;
  accountName: string | undefined;
}

/** Resultado de uma importação confirmada: criados, pulados, efeito no saldo e link para a conta. */
export function StatementImportResult({ job, accountName }: StatementImportResultProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const created = job.result?.createdCount ?? 0;
  const skipped = job.result?.skippedCount ?? 0;
  const net = job.result?.netAmount ?? 0;

  return (
    <div className="space-y-4 rounded-xl border bg-card p-4 sm:p-6">
      <div className="flex gap-3">
        <CheckCircle2 className="h-6 w-6 shrink-0 text-income" aria-hidden />
        <div className="space-y-1">
          <p className="font-medium">
            {created === 1
              ? `1 lançamento cadastrado na conta${accountName ? ` ${accountName}` : ""}.`
              : `${created} lançamentos cadastrados na conta${accountName ? ` ${accountName}` : ""}.`}
          </p>
          {skipped > 0 && (
            <p className="text-sm text-muted-foreground">
              {skipped === 1
                ? "1 lançamento já estava na conta no momento da confirmação e foi ignorado."
                : `${skipped} lançamentos já estavam na conta no momento da confirmação e foram ignorados.`}
            </p>
          )}
          <p className="text-sm">
            Efeito no saldo da conta:{" "}
            <span
              className={cn(
                "font-semibold",
                net > 0 && "text-income",
                net < 0 && "text-expense"
              )}
            >
              {net > 0 ? "+ " : ""}
              {formatMonetaryValue(net)}
            </span>
          </p>
          {job.confirmedAt && (
            <p className="text-sm text-muted-foreground">
              Importação confirmada em {formatDateTime(job.confirmedAt)}.
            </p>
          )}
        </div>
      </div>

      <Link
        href={accountTransactionsHref(job.accountId)}
        className="flex items-center justify-between gap-2 rounded-lg border px-3 py-2.5 text-sm hover:bg-muted/50"
      >
        <span>Ver as transações da conta</span>
        <ChevronRight className="h-4 w-4 text-muted-foreground" aria-hidden />
      </Link>
    </div>
  );
}
