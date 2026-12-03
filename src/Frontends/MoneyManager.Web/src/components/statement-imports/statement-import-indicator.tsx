"use client";

import { useRouter } from "next/navigation";
import { Landmark, Loader2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { StatementImportStatusBadge } from "@/components/statement-imports/statement-import-status-badge";
import { useAccounts } from "@/hooks/use-accounts";
import { useRecentStatementImports } from "@/hooks/use-statement-imports";
import { formatElapsed } from "@/lib/invoice-import";
import {
  STATEMENT_IMPORTS_HREF,
  isActiveStatementImport,
  needsStatementImportAttention,
  statementImportHref,
} from "@/lib/statement-import";

/**
 * Indicador global das importações de extrato em andamento ou aguardando revisão, ao lado do
 * indicador da fatura. Só aparece quando há alguma; a consulta periódica fica a cargo de
 * `useRecentStatementImports`.
 */
export function StatementImportIndicator() {
  const router = useRouter();
  const { data: imports, dataUpdatedAt } = useRecentStatementImports();
  const { data: accounts } = useAccounts();

  const pending = (imports ?? []).filter((job) => needsStatementImportAttention(job.status));
  if (pending.length === 0) return null;

  const anyActive = pending.some((job) => isActiveStatementImport(job.status));
  const awaitingCount = pending.filter((job) => job.status === "AwaitingReview").length;
  const label =
    awaitingCount > 0
      ? `Importações de extrato: ${awaitingCount} aguardando revisão`
      : "Importações de extrato em andamento";
  // "Agora" do texto relativo: o horário da última consulta (render puro, atualiza a cada consulta)
  const now = dataUpdatedAt;

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={<Button variant="ghost" size="icon" className="relative" aria-label={label} title={label} />}
      >
        {anyActive ? (
          <Loader2 className="h-5 w-5 animate-spin text-primary" />
        ) : (
          <Landmark className="h-5 w-5" />
        )}
        <span
          className="absolute -right-0.5 -top-0.5 flex h-4 min-w-4 items-center justify-center rounded-full bg-primary px-1 text-[10px] font-semibold text-primary-foreground"
          aria-hidden
        >
          {pending.length}
        </span>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-72 max-w-[calc(100vw-2rem)]">
        <DropdownMenuGroup>
          <DropdownMenuLabel>Importações de extrato</DropdownMenuLabel>
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          {pending.map((job) => {
            const account = accounts?.find((a) => a.id === job.accountId);
            return (
              <DropdownMenuItem
                key={job.id}
                onClick={() => router.push(statementImportHref(job.id))}
                className="flex items-center justify-between gap-2"
              >
                <span className="min-w-0">
                  <span className="block truncate text-sm">{account?.name ?? "Conta"}</span>
                  <span className="block text-xs text-muted-foreground">
                    Enviado {formatElapsed(job.createdAt, now)}
                  </span>
                </span>
                <StatementImportStatusBadge status={job.status} />
              </DropdownMenuItem>
            );
          })}
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          <DropdownMenuItem onClick={() => router.push(STATEMENT_IMPORTS_HREF)}>
            Ver todas as importações de extrato
          </DropdownMenuItem>
        </DropdownMenuGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
