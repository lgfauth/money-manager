"use client";

import { Suspense, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { AlertCircle, ArrowLeft, Info, Loader2, Upload, Wallet, XCircle } from "lucide-react";

import { Button } from "@/components/ui/button";
import { Progress } from "@/components/ui/progress";
import { PageHeader } from "@/components/shared/page-header";
import { EmptyState } from "@/components/shared/empty-state";
import { TableSkeleton } from "@/components/shared/loading-skeleton";
import { StatementImportAccountPicker } from "@/components/statement-imports/statement-import-account-picker";
import { StatementImportFilePicker } from "@/components/statement-imports/statement-import-file-picker";
import {
  useCreateStatementImport,
  useRecentStatementImports,
  useStatementImportAccounts,
} from "@/hooks/use-statement-imports";
import { ApiClientError } from "@/lib/api-errors";
import { readInvoiceImportApiError } from "@/lib/invoice-import";
import {
  MAX_DAYS_IN_PAST,
  STATEMENT_IMPORT_UPLOAD_FALLBACK,
  STATEMENT_IMPORTS_HREF,
  isActiveStatementImport,
  resolveStatementImportSourceType,
  statementImportHref,
  validateStatementImportFiles,
} from "@/lib/statement-import";
import { useBreadcrumbLabel } from "@/stores/breadcrumb-store";

interface SubmitError {
  statusCode: number | null;
  messages: string[];
}

export default function NewStatementImportPage() {
  // useSearchParams exige um limite de Suspense para a rota poder ser pré-renderizada
  return (
    <Suspense fallback={<TableSkeleton rows={4} />}>
      <NewStatementImportContent />
    </Suspense>
  );
}

function NewStatementImportContent() {
  const router = useRouter();
  const requestedAccountId = useSearchParams().get("accountId");

  const { data: accounts, isLoading, refetch, isFetching } = useStatementImportAccounts();
  const { data: recentImports } = useRecentStatementImports();
  const upload = useCreateStatementImport();

  const [chosenAccountId, setChosenAccountId] = useState<string | null>(null);
  const [files, setFiles] = useState<File[]>([]);
  const [submitError, setSubmitError] = useState<SubmitError | null>(null);
  const [showValidation, setShowValidation] = useState(false);

  useBreadcrumbLabel("new", "Nova importação");

  if (isLoading) return <TableSkeleton rows={4} />;

  if (!accounts) {
    return (
      <EmptyState
        icon={XCircle}
        title="Não foi possível carregar suas contas"
        description="Verifique sua conexão e tente de novo."
        actionLabel={isFetching ? "Carregando…" : "Tentar de novo"}
        onAction={() => void refetch()}
      />
    );
  }

  if (accounts.length === 0) {
    return (
      <EmptyState
        icon={Wallet}
        title="Nenhuma conta disponível para importação"
        description="Cadastre uma conta corrente, poupança ou de investimento em Bancos e Contas para importar o extrato dela. Contas do tipo dinheiro não recebem extrato."
        actionLabel="Ir para Bancos e Contas"
        onAction={() => router.push("/bancos-e-contas")}
      />
    );
  }

  const selectable = accounts.filter((a) => !a.isSyncedByOpenFinance);
  const requested = requestedAccountId ? accounts.find((a) => a.id === requestedAccountId) : undefined;
  const requestedIsSelectable = !!requested && !requested.isSyncedByOpenFinance;
  // Conta pedida na URL, ou a única disponível; depois, a escolhida pelo usuário
  const accountId =
    chosenAccountId ??
    (requestedIsSelectable ? requested.id : selectable.length === 1 ? selectable[0].id : null);
  const account = accounts.find((a) => a.id === accountId);

  const fileError = files.length > 0 || showValidation ? validateStatementImportFiles(files) : null;
  const accountError = showValidation && !accountId ? "Escolha a conta do extrato." : null;
  const uploading = upload.isPending;

  // 409 por importação em andamento na conta: leva o usuário até ela
  const activeImport =
    submitError?.statusCode === 409
      ? recentImports?.find((i) => i.accountId === accountId && isActiveStatementImport(i.status))
      : undefined;

  const handleAccountChange = (id: string) => {
    setChosenAccountId(id);
    setSubmitError(null);
  };

  const handleFilesChange = (next: File[]) => {
    setFiles(next);
    setSubmitError(null);
  };

  const handleSubmit = () => {
    setShowValidation(true);
    if (!accountId || validateStatementImportFiles(files) || uploading) return;

    setSubmitError(null);
    upload.mutate(
      { accountId, files },
      {
        onSuccess: (created) => router.push(statementImportHref(created.id)),
        onError: (err) => {
          const { message, errors } = readInvoiceImportApiError(err, STATEMENT_IMPORT_UPLOAD_FALLBACK);
          setSubmitError({
            statusCode: err instanceof ApiClientError ? err.statusCode : null,
            // Validação (400): o resumo genérico só aparece se não houver a lista de problemas
            messages: errors.length > 0 ? [...new Set(errors)] : [message],
          });
        },
      }
    );
  };

  return (
    <div className="space-y-6">
      <PageHeader
        title="Importar extrato"
        description="Envie o extrato da conta e revise os lançamentos antes de cadastrar."
      >
        <Button
          variant="outline"
          size="sm"
          onClick={() => router.push("/bancos-e-contas")}
          disabled={uploading}
        >
          <ArrowLeft className="mr-2 h-4 w-4" />
          Voltar
        </Button>
      </PageHeader>

      <div className="flex gap-3 rounded-xl border bg-muted/40 p-4 text-sm">
        <Info className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden />
        <ul className="list-disc space-y-1 pl-4 text-muted-foreground">
          <li>
            Prefira o formato <strong className="text-foreground">OFX</strong>, exportado pelo
            site ou aplicativo do banco (às vezes aparece como &quot;Money&quot; ou
            &quot;Microsoft Money&quot;): é o mais preciso e fica pronto na hora.
          </li>
          <li>
            Também aceitamos o extrato em PDF, fotos ou prints da tela e planilha .xlsx. Esses
            formatos são lidos por inteligência artificial em alguns minutos, e você pode sair da
            tela enquanto isso: avisamos quando a revisão estiver pronta.
          </li>
          <li>
            São importados lançamentos de até {MAX_DAYS_IN_PAST} dias atrás. Em extratos longos,
            envie um período menor.
          </li>
          <li>
            Transferências entre as suas contas entram como despesa em uma e receita na outra, se
            ainda não estiverem cadastradas como transferência.
          </li>
          <li>
            O que já está na conta é identificado e não é cadastrado de novo. Nada entra sem a sua
            revisão.
          </li>
        </ul>
      </div>

      <section className="space-y-3" aria-labelledby="statement-import-account">
        <h2 id="statement-import-account" className="text-sm font-semibold">
          1. Conta do extrato
        </h2>
        {requestedAccountId && !requestedIsSelectable && !chosenAccountId && (
          <p className="text-sm text-muted-foreground">
            {requested?.blockedReason ??
              "A conta indicada não está disponível para importação: ela foi removida ou não aceita extrato."}{" "}
            {selectable.length > 0 && "Escolha outra conta."}
          </p>
        )}
        {selectable.length === 0 && (
          <p className="text-sm text-muted-foreground">
            Todas as suas contas são sincronizadas pelo Open Finance: as entradas e saídas delas já
            chegam pelo banco vinculado.
          </p>
        )}
        <StatementImportAccountPicker
          accounts={accounts}
          value={accountId}
          onChange={handleAccountChange}
          disabled={uploading}
        />
        {accountError && <FieldError message={accountError} />}
      </section>

      <section className="space-y-3" aria-labelledby="statement-import-files">
        <h2 id="statement-import-files" className="text-sm font-semibold">
          2. Arquivos do extrato
        </h2>
        <StatementImportFilePicker files={files} onChange={handleFilesChange} disabled={uploading} />
        {fileError && <FieldError message={fileError} />}
      </section>

      {submitError && (
        <div
          role="alert"
          className="space-y-2 rounded-xl border border-expense/30 bg-expense/10 p-4 text-sm"
        >
          <p className="font-medium text-expense">Não foi possível enviar o extrato.</p>
          <ul className="space-y-1">
            {submitError.messages.map((message) => (
              <li key={message}>{message}</li>
            ))}
          </ul>
          {activeImport && (
            <Link
              href={statementImportHref(activeImport.id)}
              className="inline-block font-medium text-primary underline-offset-4 hover:underline"
            >
              Acompanhar a importação em andamento
            </Link>
          )}
          <p className="text-muted-foreground">
            {files.length === 1 ? "O arquivo continua selecionado." : "Os arquivos continuam selecionados."}
          </p>
        </div>
      )}

      <div className="space-y-3">
        {uploading && (
          <div className="space-y-1.5" role="status">
            <Progress value={upload.progress} aria-label="Progresso do envio" />
            <p className="text-xs text-muted-foreground">
              {upload.progress < 100
                ? `Enviando… ${upload.progress}%`
                : resolveStatementImportSourceType(files) === "Ofx"
                  ? "Lendo o extrato…"
                  : "Preparando os arquivos para a leitura…"}
            </p>
          </div>
        )}
        <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
          <Button
            className="w-full sm:w-auto"
            onClick={handleSubmit}
            disabled={uploading || selectable.length === 0}
          >
            {uploading ? (
              <Loader2 className="mr-2 h-4 w-4 animate-spin" />
            ) : (
              <Upload className="mr-2 h-4 w-4" />
            )}
            {uploading ? "Enviando…" : "Enviar extrato"}
          </Button>
          <Button
            variant="ghost"
            className="w-full sm:w-auto"
            onClick={() => router.push(STATEMENT_IMPORTS_HREF)}
            disabled={uploading}
          >
            Ver importações anteriores
          </Button>
        </div>
        {account && !uploading && (
          <p className="text-xs text-muted-foreground">O extrato será comparado com a conta {account.name}.</p>
        )}
      </div>
    </div>
  );
}

function FieldError({ message }: { message: string }) {
  return (
    <p className="flex items-start gap-2 text-sm text-expense" role="alert">
      <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
      {message}
    </p>
  );
}
