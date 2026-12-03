"use client";

import { useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { FileUp, Inbox, Trash2, XCircle } from "lucide-react";

import { Button } from "@/components/ui/button";
import { PageHeader } from "@/components/shared/page-header";
import { EmptyState } from "@/components/shared/empty-state";
import { TableSkeleton } from "@/components/shared/loading-skeleton";
import { ConfirmDialog } from "@/components/shared/confirm-dialog";
import { StatementImportStatusBadge } from "@/components/statement-imports/statement-import-status-badge";
import { useAccounts } from "@/hooks/use-accounts";
import { useDiscardStatementImport, useRecentStatementImports } from "@/hooks/use-statement-imports";
import { formatDateOnly } from "@/lib/dates";
import { formatDateTime } from "@/lib/invoice-import";
import {
  describeStatementImportFiles,
  newStatementImportHref,
  statementImportHref,
} from "@/lib/statement-import";
import type { AccountStatementImportResponseDto } from "@/types/statement-import";

/** Ação principal de cada importação, conforme o estado. */
function primaryAction(job: AccountStatementImportResponseDto): { label: string; href: string } {
  switch (job.status) {
    case "AwaitingReview":
      return { label: "Revisar", href: statementImportHref(job.id) };
    case "Confirmed":
      return { label: "Ver resultado", href: statementImportHref(job.id) };
    case "Failed":
      return { label: "Enviar novamente", href: newStatementImportHref(job.accountId) };
    case "Discarded":
      return { label: "Ver detalhes", href: statementImportHref(job.id) };
    default:
      return { label: "Acompanhar", href: statementImportHref(job.id) };
  }
}

const canDiscard = (job: AccountStatementImportResponseDto) =>
  job.status === "AwaitingReview" || job.status === "Failed";

export default function StatementImportsPage() {
  const router = useRouter();
  const { data: imports, isLoading, refetch, isFetching } = useRecentStatementImports();
  const { data: accounts } = useAccounts();
  const discard = useDiscardStatementImport();
  const [discardingId, setDiscardingId] = useState<string | null>(null);

  const header = (
    <PageHeader
      title="Importações de extrato"
      description="As 20 importações mais recentes. Revise, confirme e veja o resultado."
    >
      <Button size="sm" onClick={() => router.push(newStatementImportHref())}>
        <FileUp className="mr-2 h-4 w-4" />
        Importar extrato
      </Button>
    </PageHeader>
  );

  if (isLoading) {
    return (
      <div className="space-y-6">
        {header}
        <TableSkeleton rows={4} />
      </div>
    );
  }

  if (!imports) {
    return (
      <div className="space-y-6">
        {header}
        <EmptyState
          icon={XCircle}
          title="Não foi possível carregar as importações"
          description="Verifique sua conexão e tente de novo."
          actionLabel={isFetching ? "Carregando…" : "Tentar de novo"}
          onAction={() => void refetch()}
        />
      </div>
    );
  }

  const handleDiscard = () => {
    if (!discardingId) return;
    discard.mutate(discardingId, { onSettled: () => setDiscardingId(null) });
  };

  return (
    <div className="space-y-6">
      {header}

      {imports.length === 0 ? (
        <EmptyState
          icon={Inbox}
          title="Nenhuma importação ainda"
          description="Envie o extrato de uma conta em OFX, PDF, fotos ou planilha .xlsx. Você revisa os lançamentos antes de cadastrar."
          actionLabel="Importar extrato"
          onAction={() => router.push(newStatementImportHref())}
        />
      ) : (
        <ul className="divide-y rounded-xl border bg-card">
          {imports.map((job) => {
            const account = accounts?.find((a) => a.id === job.accountId);
            const action = primaryAction(job);
            const period = job.statement?.periodStart || job.statement?.periodEnd
              ? `${formatDateOnly(job.statement?.periodStart, { short: true })} a ${formatDateOnly(job.statement?.periodEnd, { short: true })}`
              : null;
            const created = job.status === "Confirmed" ? (job.result?.createdCount ?? 0) : null;

            return (
              <li
                key={job.id}
                className="flex flex-col gap-3 p-3 sm:flex-row sm:items-center sm:justify-between sm:p-4"
              >
                <Link
                  href={statementImportHref(job.id)}
                  className="min-w-0 flex-1 space-y-1 hover:opacity-80"
                >
                  <span className="flex min-w-0 flex-wrap items-center gap-2">
                    <span
                      className="h-3 w-3 shrink-0 rounded-full"
                      style={{ backgroundColor: account?.color ?? "var(--muted-foreground)" }}
                      aria-hidden
                    />
                    <span className="truncate font-medium">{account?.name ?? "Conta removida"}</span>
                    <StatementImportStatusBadge status={job.status} />
                  </span>
                  <span className="block text-xs text-muted-foreground">
                    Enviado em {formatDateTime(job.createdAt)} ·{" "}
                    {describeStatementImportFiles(job.sourceType, job.fileCount)}
                    {period && <> · Período {period}</>}
                    {created !== null && (
                      <> · {created === 1 ? "1 lançamento criado" : `${created} lançamentos criados`}</>
                    )}
                  </span>
                </Link>
                <div className="flex w-full shrink-0 gap-2 sm:w-auto">
                  {canDiscard(job) && (
                    <Button
                      variant="ghost"
                      size="sm"
                      className="flex-1 sm:flex-none"
                      onClick={() => setDiscardingId(job.id)}
                      disabled={discard.isPending}
                    >
                      <Trash2 className="mr-1 h-4 w-4" />
                      Descartar
                    </Button>
                  )}
                  <Button
                    variant={job.status === "AwaitingReview" ? "default" : "outline"}
                    size="sm"
                    className="flex-1 sm:flex-none"
                    onClick={() => router.push(action.href)}
                  >
                    {action.label}
                  </Button>
                </div>
              </li>
            );
          })}
        </ul>
      )}

      <ConfirmDialog
        open={discardingId !== null}
        onOpenChange={(open) => !open && setDiscardingId(null)}
        title="Descartar importação?"
        description="Nenhum lançamento deste extrato será cadastrado. Para importá-lo depois, será preciso enviar o arquivo de novo."
        confirmLabel="Descartar"
        variant="destructive"
        onConfirm={handleDiscard}
      />
    </div>
  );
}
