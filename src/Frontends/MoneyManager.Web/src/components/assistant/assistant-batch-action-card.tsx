"use client";

import { useEffect, useState } from "react";
import { AlertCircle, ArrowRight, Ban, Check, Clock, Loader2, MinusCircle, Tags } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useCancelAssistantAction, useConfirmAssistantAction } from "@/hooks/use-assistant";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import {
  formatBatchSummary,
  formatCalendarDate,
  formatTimeInBrazil,
  getEffectiveActionStatus,
} from "@/lib/assistant-display";
import type { AssistantChatAction, AssistantPendingActionItemDto } from "@/types/assistant";

interface AssistantBatchActionCardProps {
  action: AssistantChatAction;
}

/** Resultado de uma transação depois que o lote foi confirmado. */
function ItemResult({ item }: { item: AssistantPendingActionItemDto }) {
  switch (item.status) {
    case "Applied":
      return (
        <p className="flex items-center gap-1.5 text-emerald-700 dark:text-emerald-400">
          <Check className="size-3.5 shrink-0" aria-hidden />
          Categoria alterada.
        </p>
      );
    case "Failed":
      return (
        <p className="flex items-start gap-1.5 text-destructive">
          <AlertCircle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
          <span>Não alterada. {item.failureMessage}</span>
        </p>
      );
    case "NotSelected":
      return (
        <p className="flex items-center gap-1.5 text-muted-foreground">
          <MinusCircle className="size-3.5 shrink-0" aria-hidden />
          Não selecionada.
        </p>
      );
    default:
      // Confirmação interrompida no meio: o lote foi confirmado, mas esta não teve resultado
      return (
        <p className="flex items-start gap-1.5 text-muted-foreground">
          <AlertCircle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
          <span>Não confirmada. Confira na lista de transações.</span>
        </p>
      );
  }
}

/**
 * Cartão de confirmação de uma recategorização em lote proposta pelo assistente: uma linha por
 * transação, com caixa de seleção, e um único "Confirmar selecionadas". Só grava no clique. Depois
 * da decisão, cada linha mostra o resultado (alterada, não alterada com o motivo, não selecionada)
 * e o cartão mostra o resumo, também ao reabrir a conversa.
 */
export function AssistantBatchActionCard({ action }: AssistantBatchActionCardProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const confirm = useConfirmAssistantAction();
  const cancel = useCancelAssistantAction();
  const [now, setNow] = useState(() => Date.now());
  const [selected, setSelected] = useState<ReadonlySet<string>>(
    () => new Set(action.items.map((item) => item.transactionId))
  );

  // Vira "expirada" na tela quando o prazo acaba, sem esperar outro clique
  useEffect(() => {
    if (action.status !== "Pending") return;
    const remaining = Date.parse(action.expiresAt) - Date.now();
    if (!Number.isFinite(remaining) || remaining <= 0) return;
    const timer = setTimeout(() => setNow(Date.now()), remaining + 500);
    return () => clearTimeout(timer);
  }, [action.status, action.expiresAt]);

  const status = getEffectiveActionStatus(action, now);
  const isBusy = confirm.isPending || cancel.isPending;
  const canDecide = status === "Pending" && !action.failureMessage;
  const total = action.items.length;
  const selectedCount = action.items.filter((item) => selected.has(item.transactionId)).length;
  const allSelected = selectedCount === total;

  function toggle(transactionId: string) {
    setSelected((current) => {
      const next = new Set(current);
      if (next.has(transactionId)) next.delete(transactionId);
      else next.add(transactionId);
      return next;
    });
  }

  function toggleAll() {
    setSelected(allSelected ? new Set() : new Set(action.items.map((item) => item.transactionId)));
  }

  function handleConfirm() {
    // Tudo selecionado vai sem lista: a API confirma o lote inteiro
    const transactionIds = allSelected
      ? undefined
      : action.items.filter((item) => selected.has(item.transactionId)).map((item) => item.transactionId);
    confirm.mutate({ actionId: action.id, transactionIds });
  }

  return (
    <div className="space-y-2 rounded-lg border bg-muted/30 p-3 text-xs">
      <p className="flex items-center gap-1.5 text-sm font-medium">
        <Tags className="size-3.5 text-muted-foreground" aria-hidden />
        Mudar categoria de {total} {total === 1 ? "transação" : "transações"}
      </p>

      {canDecide && total > 1 && (
        <label className="flex w-fit cursor-pointer items-center gap-2 text-muted-foreground">
          <input
            type="checkbox"
            className="size-3.5 accent-primary"
            checked={allSelected}
            onChange={toggleAll}
            disabled={isBusy}
          />
          Selecionar todas
        </label>
      )}

      <ul className="max-h-80 space-y-1.5 overflow-y-auto pr-1">
        {action.items.map((item) => {
          const amount = formatMonetaryValue(item.amount, item.currency || "BRL");
          const content = (
            <div className="min-w-0 flex-1 space-y-1">
              <p className="break-words font-medium">{item.description}</p>
              <p className="text-muted-foreground">
                {formatCalendarDate(item.date)} · {amount}
                {item.installments > 1 && ` em ${item.installments}x`}
                {item.source === "Card" ? " · cartão" : " · conta"}
              </p>
              <div className="flex flex-wrap items-center gap-1.5">
                <span className="rounded-md bg-muted px-1.5 py-0.5 text-muted-foreground">
                  <span className="sr-only">De </span>
                  {item.fromCategoryName}
                </span>
                <ArrowRight className="size-3 text-muted-foreground" aria-hidden />
                <span className="rounded-md bg-primary/10 px-1.5 py-0.5 font-medium text-primary">
                  <span className="sr-only">para </span>
                  {item.toCategoryName}
                </span>
              </div>
              {item.installments > 1 && (
                <p className="text-muted-foreground">Vale para todas as {item.installments} parcelas.</p>
              )}
              {status === "Confirmed" && <ItemResult item={item} />}
            </div>
          );

          return (
            <li key={item.transactionId} className="rounded-md border bg-background/60 p-2">
              {canDecide ? (
                <label className="flex cursor-pointer items-start gap-2">
                  <input
                    type="checkbox"
                    className="mt-0.5 size-3.5 shrink-0 accent-primary"
                    checked={selected.has(item.transactionId)}
                    onChange={() => toggle(item.transactionId)}
                    disabled={isBusy}
                    aria-label={`Incluir ${item.description}`}
                  />
                  {content}
                </label>
              ) : (
                content
              )}
            </li>
          );
        })}
      </ul>

      <div aria-live="polite">
        {action.failureMessage ? (
          <p role="alert" className="flex items-start gap-1.5 text-destructive">
            <AlertCircle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
            <span>{action.failureMessage}</span>
          </p>
        ) : status === "Confirmed" ? (
          <p className="flex items-center gap-1.5 font-medium">
            <Check className="size-3.5 text-emerald-700 dark:text-emerald-400" aria-hidden />
            {formatBatchSummary(action.items)}.
          </p>
        ) : status === "Cancelled" ? (
          <p className="flex items-center gap-1.5 text-muted-foreground">
            <Ban className="size-3.5" aria-hidden />
            Cancelada. Nada foi alterado.
          </p>
        ) : status === "Expired" ? (
          <p className="flex items-center gap-1.5 text-muted-foreground">
            <Clock className="size-3.5" aria-hidden />
            Expirou sem confirmação. Nada foi alterado.
          </p>
        ) : null}
      </div>

      {canDecide && (
        <div className="flex flex-wrap items-center gap-2 pt-1">
          <Button size="sm" disabled={isBusy || selectedCount === 0} onClick={handleConfirm}>
            {confirm.isPending && <Loader2 className="animate-spin" aria-hidden />}
            Confirmar selecionadas ({selectedCount})
          </Button>
          <Button size="sm" variant="outline" disabled={isBusy} onClick={() => cancel.mutate({ actionId: action.id })}>
            {cancel.isPending && <Loader2 className="animate-spin" aria-hidden />}
            Cancelar
          </Button>
          <span className="text-muted-foreground">Confirme até {formatTimeInBrazil(action.expiresAt)}.</span>
        </div>
      )}
    </div>
  );
}
