"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import { toast } from "sonner";
import { History, Loader2, RotateCcw } from "lucide-react";

import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/shared/confirm-dialog";
import {
  StatementBalanceCheck,
  StatementImportSummary,
  StatementImportWarnings,
} from "@/components/statement-imports/statement-import-summary";
import {
  StatementImportItems,
  type StatementReviewRow,
} from "@/components/statement-imports/statement-import-items";
import { StatementImportItemEditor } from "@/components/statement-imports/statement-import-item-editor";
import { useCategories } from "@/hooks/use-categories";
import { useConfirmStatementImport } from "@/hooks/use-statement-imports";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import { ApiClientError } from "@/lib/api-errors";
import { formatDateTime, readInvoiceImportApiError } from "@/lib/invoice-import";
import {
  brazilToday,
  buildInitialStatementReviewState,
  compareStatementBalance,
  currentStatementItemWarnings,
  describeStatementItemForErrors,
  isBlockingItemWarning,
  isSameStatementReviewState,
  restoreStatementReviewState,
  reviewGroupOf,
  signedStatementAmount,
  toConfirmStatementItem,
  type StatementReviewItemState,
  type StatementReviewState,
} from "@/lib/statement-import";
import { useAuthStore } from "@/stores/auth-store";
import { useStatementImportDraftStore } from "@/stores/statement-import-draft-store";
import type {
  AccountStatementImportResponseDto,
  StatementImportAccountResponseDto,
} from "@/types/statement-import";

const CONFIRM_FALLBACK_MESSAGE = "Não foi possível importar os lançamentos. Tente de novo.";

interface InitialReview {
  review: StatementReviewState;
  /** Quando o rascunho recuperado foi salvo (ISO), ou null se a revisão partiu do servidor. */
  restoredAt: string | null;
  /** Havia rascunho de outra versão da importação: foi descartado. */
  staleDraft: boolean;
}

/** Parte do rascunho salvo no navegador quando ele é da mesma versão da importação. */
function loadInitialReview(
  job: AccountStatementImportResponseDto,
  userId: string | null
): InitialReview {
  const { drafts, userId: owner } = useStatementImportDraftStore.getState();
  const draft = userId && owner === userId ? drafts[job.id] : undefined;
  if (!draft)
    return { review: buildInitialStatementReviewState(job), restoredAt: null, staleDraft: false };
  if (draft.version !== job.version)
    return { review: buildInitialStatementReviewState(job), restoredAt: null, staleDraft: true };
  return {
    review: restoreStatementReviewState(job, draft.review),
    restoredAt: draft.savedAt,
    staleDraft: false,
  };
}

interface ConfirmErrors {
  general: string[];
  byItem: Record<string, string>;
}

interface StatementImportReviewProps {
  job: AccountStatementImportResponseDto;
  account: Pick<StatementImportAccountResponseDto, "name" | "type" | "color"> | undefined;
}

/**
 * Revisão de uma importação de extrato aguardando confirmação: resumo, comparação de saldo,
 * lançamentos em três grupos (seleção e edição) e confirmação. As edições ficam só no navegador
 * até a confirmação, salvas como rascunho por importação e versão (`statement-import-draft-store`).
 */
export function StatementImportReview({ job, account }: StatementImportReviewProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const { data: categories } = useCategories();
  const confirm = useConfirmStatementImport();

  const userId = useAuthStore((s) => s.user?.id ?? null);
  const saveDraft = useStatementImportDraftStore((s) => s.saveDraft);
  const clearDraft = useStatementImportDraftStore((s) => s.clearDraft);

  const [initial] = useState(() => loadInitialReview(job, userId));
  const [review, setReview] = useState<StatementReviewState>(initial.review);
  const [restoredAt, setRestoredAt] = useState(initial.restoredAt);
  const [undoOpen, setUndoOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [errors, setErrors] = useState<ConfirmErrors | null>(null);
  // Proteção contra duplo clique: impede um segundo envio antes de o primeiro terminar
  const submittingRef = useRef(false);

  const today = brazilToday();

  // Estado lido do servidor: base para saber se há alterações e para desfazê-las
  const serverReview = useMemo(() => buildInitialStatementReviewState(job), [job]);
  const isDirty = !isSameStatementReviewState(review, serverReview);

  // Rascunho de outra versão (a importação mudou no servidor): descartado com aviso
  useEffect(() => {
    if (!initial.staleDraft) return;
    clearDraft(job.id);
    toast.info("A importação foi atualizada. Suas alterações anteriores foram descartadas.", {
      id: `statement-import-draft-stale-${job.id}`,
    });
  }, [initial.staleDraft, clearDraft, job.id]);

  // Salva o rascunho a cada alteração; sem alterações, não guarda nada
  useEffect(() => {
    if (!userId) return;
    if (isDirty) saveDraft(userId, job.id, job.version, review);
    else clearDraft(job.id);
  }, [review, isDirty, userId, job.id, job.version, saveDraft, clearDraft]);

  const categoryNames = useMemo(
    () => new Map((categories ?? []).map((c) => [c.id, c.name])),
    [categories]
  );

  const rows: StatementReviewRow[] = job.items.map((item) => {
    const state = review.items[item.id];
    const group = item.isReadOnly ? "registered" : reviewGroupOf(item.matchStatus);
    const warnings = currentStatementItemWarnings(item, state, today);
    return {
      item,
      state,
      group,
      warnings,
      hasBlocking: warnings.some(isBlockingItemWarning),
      categoryName: state.categoryId ? (categoryNames.get(state.categoryId) ?? null) : null,
      serverError: errors?.byItem[item.id] ?? null,
    };
  });

  const selectedRows = rows.filter((r) => r.state.selected && r.group !== "registered");
  const credits = selectedRows.filter((r) => r.state.type === "Income");
  const debits = selectedRows.filter((r) => r.state.type === "Expense");
  const creditsTotal = credits.reduce((sum, r) => sum + r.state.amount, 0);
  const debitsTotal = debits.reduce((sum, r) => sum + r.state.amount, 0);
  const selectedEffect = selectedRows.reduce((sum, r) => sum + signedStatementAmount(r.state), 0);
  const blockedSelected = selectedRows.filter((r) => r.hasBlocking);
  const balance = compareStatementBalance(job, selectedEffect);

  const blockers: string[] = [];
  if (selectedRows.length === 0) blockers.push("Marque ao menos um lançamento.");
  if (blockedSelected.length > 0)
    blockers.push(
      blockedSelected.length === 1
        ? "Corrija ou desmarque 1 lançamento com alerta que impede a importação."
        : `Corrija ou desmarque ${blockedSelected.length} lançamentos com alerta que impede a importação.`
    );
  const canConfirm = blockers.length === 0 && !confirm.isPending;

  // --- Ações ---

  const updateItem = (itemId: string, changes: Partial<StatementReviewItemState>) =>
    setReview((prev) => ({
      items: { ...prev.items, [itemId]: { ...prev.items[itemId], ...changes } },
    }));

  const toggleItem = (itemId: string) =>
    updateItem(itemId, { selected: !review.items[itemId].selected });

  const setSelected = (itemIds: string[], selected: boolean) =>
    setReview((prev) => {
      const items = { ...prev.items };
      for (const id of itemIds) items[id] = { ...items[id], selected };
      return { items };
    });

  const handleConfirm = () => {
    setConfirmOpen(false);
    // O servidor também recusa a segunda confirmação (409), mas ela nem sai daqui
    if (submittingRef.current || confirm.isPending) return;
    submittingRef.current = true;
    setErrors(null);
    confirm.mutate(
      {
        id: job.id,
        data: { items: selectedRows.map((r) => toConfirmStatementItem(r.item.id, r.state)) },
      },
      {
        onSettled: () => {
          submittingRef.current = false;
        },
        onError: (error) => {
          const { message, errors: problems } = readInvoiceImportApiError(
            error,
            CONFIRM_FALLBACK_MESSAGE
          );
          if (!(error instanceof ApiClientError) || error.statusCode !== 400) {
            setErrors({ general: [message, ...problems], byItem: {} });
            return;
          }
          // 400: "message" é o resumo; "errors" traz "Descrição (dd/MM): problema" por lançamento
          const byItem: Record<string, string> = {};
          const general: string[] = [message];
          for (const problem of problems) {
            const row = selectedRows.find((r) =>
              problem.startsWith(`${describeStatementItemForErrors(r.state)}:`)
            );
            if (row && !byItem[row.item.id]) byItem[row.item.id] = problem;
            else general.push(problem);
          }
          setErrors({ general, byItem });
        },
      }
    );
  };

  const handleUndo = () => {
    setUndoOpen(false);
    setReview(serverReview);
    setRestoredAt(null);
    setErrors(null);
    clearDraft(job.id);
  };

  const editingRow =
    rows.find((r) => r.item.id === editingId && r.group !== "registered") ?? null;

  const countText = (n: number) => (n === 1 ? "1 lançamento" : `${n} lançamentos`);

  return (
    <div className="space-y-6 pb-4">
      <StatementImportWarnings warnings={job.warnings} />

      <StatementImportSummary job={job} account={account} />

      {balance && <StatementBalanceCheck comparison={balance} />}

      {(isDirty || initial.staleDraft) && (
        <div
          role="status"
          className="flex flex-col gap-3 rounded-lg border bg-muted/40 p-3 text-sm sm:flex-row sm:items-center sm:justify-between"
        >
          <p className="flex gap-2 text-muted-foreground">
            <History className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            <span>
              {!isDirty
                ? "Esta importação foi atualizada desde a sua última visita, por isso as alterações que você tinha feito foram descartadas. A revisão mostra os dados atuais."
                : restoredAt
                  ? `Você voltou de onde parou: recuperamos as alterações feitas em ${formatDateTime(restoredAt)}. Elas ficam salvas neste navegador até você importar ou descartar.`
                  : "Suas alterações ficam salvas neste navegador: você pode sair e voltar depois sem perdê-las."}
            </span>
          </p>
          {isDirty && (
            <Button
              size="sm"
              variant="outline"
              className="shrink-0"
              onClick={() => setUndoOpen(true)}
              disabled={confirm.isPending}
            >
              <RotateCcw className="mr-2 h-4 w-4" />
              Desfazer alterações
            </Button>
          )}
        </div>
      )}

      <StatementImportItems
        rows={rows}
        onToggle={toggleItem}
        onSetSelected={setSelected}
        onEdit={setEditingId}
      />

      {errors && (errors.general.length > 0 || Object.keys(errors.byItem).length > 0) && (
        <div
          role="alert"
          className="space-y-1 rounded-lg border border-expense/30 bg-expense/10 p-3 text-sm text-expense"
        >
          {errors.general.map((m) => (
            <p key={m}>{m}</p>
          ))}
          {Object.keys(errors.byItem).length > 0 && (
            <p>Os lançamentos com problema estão indicados na lista.</p>
          )}
        </div>
      )}

      {/* Totais e confirmação: fixos no rodapé no desktop; no celular, no fim da lista */}
      <div className="rounded-xl border bg-card/95 p-4 shadow-lg backdrop-blur md:sticky md:bottom-4 md:z-10">
        <div className="flex flex-col gap-3 md:flex-row md:items-center md:justify-between">
          <dl className="grid flex-1 grid-cols-2 gap-3 text-sm sm:grid-cols-3">
            <div>
              <dt className="text-muted-foreground">Créditos selecionados</dt>
              <dd className="font-semibold text-income">
                {credits.length} · {formatMonetaryValue(creditsTotal)}
              </dd>
            </div>
            <div>
              <dt className="text-muted-foreground">Débitos selecionados</dt>
              <dd className="font-semibold text-expense">
                {debits.length} · {formatMonetaryValue(debitsTotal)}
              </dd>
            </div>
            <div className="col-span-2 sm:col-span-1">
              <dt className="text-muted-foreground">Efeito no saldo</dt>
              <dd className="font-semibold">{formatMonetaryValue(selectedEffect)}</dd>
            </div>
          </dl>
          <Button
            className="w-full md:w-auto"
            disabled={!canConfirm}
            onClick={() => setConfirmOpen(true)}
          >
            {confirm.isPending && <Loader2 className="mr-2 h-4 w-4 animate-spin" />}
            {confirm.isPending ? "Importando…" : `Importar ${countText(selectedRows.length)}`}
          </Button>
        </div>
        {blockers.length > 0 && (
          <ul className="mt-2 space-y-0.5 text-xs text-expense">
            {blockers.map((b) => (
              <li key={b}>{b}</li>
            ))}
          </ul>
        )}
      </div>

      <StatementImportItemEditor
        item={editingRow?.item ?? null}
        state={editingRow?.state ?? null}
        warnings={editingRow?.warnings ?? []}
        onOpenChange={(open) => !open && setEditingId(null)}
        onSave={updateItem}
      />

      <ConfirmDialog
        open={confirmOpen}
        onOpenChange={setConfirmOpen}
        title="Importar lançamentos?"
        description={[
          `${countText(selectedRows.length)} ${selectedRows.length === 1 ? "será cadastrado" : "serão cadastrados"} na conta${account ? ` ${account.name}` : ""}:`,
          `${credits.length} ${credits.length === 1 ? "crédito" : "créditos"} (${formatMonetaryValue(creditsTotal)}) e ${debits.length} ${debits.length === 1 ? "débito" : "débitos"} (${formatMonetaryValue(debitsTotal)}).`,
          `O saldo da conta muda em ${formatMonetaryValue(selectedEffect)}.`,
        ].join(" ")}
        confirmLabel="Importar"
        onConfirm={handleConfirm}
      />

      <ConfirmDialog
        open={undoOpen}
        onOpenChange={setUndoOpen}
        title="Desfazer alterações?"
        description="Seleções e edições voltam a ser as sugeridas na leitura do extrato."
        confirmLabel="Desfazer"
        onConfirm={handleUndo}
      />
    </div>
  );
}
