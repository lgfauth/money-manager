"use client";

import { useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { ArrowLeft, FileUp, FileX, Loader2, RotateCcw, Trash2, XCircle } from "lucide-react";

import { Button } from "@/components/ui/button";
import { PageHeader } from "@/components/shared/page-header";
import { EmptyState } from "@/components/shared/empty-state";
import { TableSkeleton } from "@/components/shared/loading-skeleton";
import { ConfirmDialog } from "@/components/shared/confirm-dialog";
import { StatementImportProgress } from "@/components/statement-imports/statement-import-progress";
import { StatementImportStatusBadge } from "@/components/statement-imports/statement-import-status-badge";
import { StatementImportSummary } from "@/components/statement-imports/statement-import-summary";
import { StatementImportReview } from "@/components/statement-imports/statement-import-review";
import { StatementImportResult } from "@/components/statement-imports/statement-import-result";
import { useAccounts } from "@/hooks/use-accounts";
import { useDiscardStatementImport, useStatementImport } from "@/hooks/use-statement-imports";
import { ApiClientError } from "@/lib/api-errors";
import { formatDateTime } from "@/lib/invoice-import";
import { STATEMENT_IMPORTS_HREF, newStatementImportHref } from "@/lib/statement-import";
import { useBreadcrumbLabel } from "@/stores/breadcrumb-store";
import { useStatementImportDraftStore } from "@/stores/statement-import-draft-store";
import type { AccountResponseDto } from "@/types/account";
import type { AccountStatementImportResponseDto } from "@/types/statement-import";

export default function StatementImportPage() {
  const params = useParams<{ importId: string }>();
  const router = useRouter();
  const importId = params?.importId;

  const { data: job, isLoading, error, refetch, isFetching } = useStatementImport(importId);
  const { data: accounts } = useAccounts();
  const account = accounts?.find((a) => a.id === job?.accountId);
  const discard = useDiscardStatementImport();
  const [discardOpen, setDiscardOpen] = useState(false);

  useBreadcrumbLabel(importId, "Importação");

  // Rascunho da revisão só serve enquanto ela aguarda revisão (ex.: confirmada em outra aba)
  const clearDraft = useStatementImportDraftStore((s) => s.clearDraft);
  const notFound = error instanceof ApiClientError && error.statusCode === 404;
  const leftReview = job !== undefined && job.status !== "AwaitingReview";
  useEffect(() => {
    if (importId && (leftReview || (!job && notFound))) clearDraft(importId);
  }, [importId, leftReview, job, notFound, clearDraft]);

  if (isLoading) {
    return <TableSkeleton rows={4} />;
  }

  if (!job) {
    return notFound ? (
      <EmptyState
        icon={FileX}
        title="Importação não encontrada"
        description="Esta importação de extrato não existe ou não pertence à sua conta."
        actionLabel="Ver importações de extrato"
        onAction={() => router.push(STATEMENT_IMPORTS_HREF)}
      />
    ) : (
      <EmptyState
        icon={XCircle}
        title="Não foi possível carregar a importação"
        description="Verifique sua conexão e tente de novo."
        actionLabel={isFetching ? "Carregando…" : "Tentar de novo"}
        onAction={() => void refetch()}
      />
    );
  }

  const canDiscard = job.status === "AwaitingReview" || job.status === "Failed";

  const handleDiscard = () => {
    discard.mutate(job.id, { onSettled: () => setDiscardOpen(false) });
  };

  return (
    <div className="space-y-6">
      <PageHeader
        title="Importação de extrato"
        description={account ? `Conta ${account.name}` : undefined}
      >
        <Button variant="outline" size="sm" onClick={() => router.push(STATEMENT_IMPORTS_HREF)}>
          <ArrowLeft className="mr-2 h-4 w-4" />
          Voltar
        </Button>
        {canDiscard && (
          <Button
            variant="outline"
            size="sm"
            onClick={() => setDiscardOpen(true)}
            disabled={discard.isPending}
          >
            <Trash2 className="mr-2 h-4 w-4" />
            Descartar
          </Button>
        )}
        {job.status === "Failed" && (
          <Button size="sm" onClick={() => router.push(newStatementImportHref(job.accountId))}>
            <RotateCcw className="mr-2 h-4 w-4" />
            Enviar novamente
          </Button>
        )}
        {job.status === "Confirmed" && (
          <Button size="sm" onClick={() => router.push(newStatementImportHref(job.accountId))}>
            <FileUp className="mr-2 h-4 w-4" />
            Importar outro extrato
          </Button>
        )}
      </PageHeader>

      <div className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
        <StatementImportStatusBadge status={job.status} />
        <span>Enviado em {formatDateTime(job.createdAt)}</span>
      </div>

      <StatementImportStatusContent job={job} account={account} />

      <ConfirmDialog
        open={discardOpen}
        onOpenChange={setDiscardOpen}
        title="Descartar importação?"
        description="Nenhum lançamento deste extrato será cadastrado. Para importá-lo depois, será preciso enviar o arquivo de novo."
        confirmLabel="Descartar"
        variant="destructive"
        onConfirm={handleDiscard}
      />
    </div>
  );
}

function StatementImportStatusContent({
  job,
  account,
}: {
  job: AccountStatementImportResponseDto;
  account: AccountResponseDto | undefined;
}) {
  switch (job.status) {
    case "Queued":
    case "Processing":
      return <StatementImportProgress job={job} />;

    case "Confirming":
      return (
        <div role="status" className="flex items-center gap-3 rounded-xl border bg-card p-4 sm:p-6">
          <Loader2 className="h-5 w-5 shrink-0 animate-spin text-primary" aria-hidden />
          <div>
            <p className="font-medium">Cadastrando os lançamentos…</p>
            <p className="text-sm text-muted-foreground">
              Isso leva poucos segundos. A página se atualiza sozinha ao terminar.
            </p>
          </div>
        </div>
      );

    case "Failed":
      return (
        <div
          role="alert"
          className="space-y-2 rounded-xl border border-expense/30 bg-expense/10 p-4 sm:p-6"
        >
          <p className="font-medium text-expense">Não foi possível importar o extrato.</p>
          <p className="text-sm">
            {job.errorMessage ??
              (job.fileCount > 1
                ? "Ocorreu um erro ao ler os arquivos enviados."
                : "Ocorreu um erro ao ler o arquivo enviado.")}
          </p>
          <p className="text-sm text-muted-foreground">
            Nenhum lançamento foi cadastrado. Você pode enviar o extrato novamente ou descartar esta
            importação.
          </p>
        </div>
      );

    case "AwaitingReview":
      // A chave com a versão descarta as edições locais se o servidor alterar a importação
      return <StatementImportReview key={`${job.id}-${job.version}`} job={job} account={account} />;

    case "Confirmed":
      return (
        <div className="space-y-6">
          <StatementImportResult job={job} accountName={account?.name} />
          <StatementImportSummary job={job} account={account} />
        </div>
      );

    case "Discarded":
      return (
        <div className="rounded-xl border bg-card p-4 text-sm text-muted-foreground sm:p-6">
          Esta importação foi descartada e nenhum lançamento foi cadastrado.
        </div>
      );

    default:
      return null;
  }
}
