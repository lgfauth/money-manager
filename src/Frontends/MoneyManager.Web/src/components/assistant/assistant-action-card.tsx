"use client";

import { useEffect, useState } from "react";
import { AlertCircle, ArrowRight, Ban, Check, Clock, Loader2, Tags } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useCancelAssistantAction, useConfirmAssistantAction } from "@/hooks/use-assistant";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import { formatCalendarDate, getEffectiveActionStatus } from "@/lib/assistant-display";
import type { AssistantChatAction } from "@/types/assistant";

interface AssistantActionCardProps {
  action: AssistantChatAction;
}

/** "14:32" no horário de Brasília. */
function formatTime(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  return new Intl.DateTimeFormat("pt-BR", {
    timeZone: "America/Sao_Paulo",
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  }).format(date);
}

/**
 * Cartão de confirmação de uma mudança de categoria proposta pelo assistente: mostra o antes e o
 * depois e só grava no clique em Confirmar. Os botões somem depois da decisão e o cartão passa a
 * mostrar a situação (aplicada, cancelada ou expirada), também ao reabrir a conversa.
 */
export function AssistantActionCard({ action }: AssistantActionCardProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const confirm = useConfirmAssistantAction();
  const cancel = useCancelAssistantAction();
  const [now, setNow] = useState(() => Date.now());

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
  const amount = formatMonetaryValue(action.amount, action.currency || "BRL");

  return (
    <div className="space-y-2 rounded-lg border bg-muted/30 p-3 text-xs" aria-live="polite">
      <p className="flex items-center gap-1.5 text-sm font-medium">
        <Tags className="size-3.5 text-muted-foreground" aria-hidden />
        Mudar categoria
      </p>

      <div className="space-y-0.5">
        <p className="break-words font-medium">{action.description}</p>
        <p className="text-muted-foreground">
          {formatCalendarDate(action.date)} · {amount}
          {action.installments > 1 && ` em ${action.installments}x`}
          {action.source === "Card" ? " · cartão" : " · conta"}
        </p>
      </div>

      <div className="flex flex-wrap items-center gap-1.5">
        <span className="rounded-md bg-muted px-1.5 py-0.5 text-muted-foreground">
          <span className="sr-only">De </span>
          {action.fromCategoryName}
        </span>
        <ArrowRight className="size-3 text-muted-foreground" aria-hidden />
        <span className="rounded-md bg-primary/10 px-1.5 py-0.5 font-medium text-primary">
          <span className="sr-only">para </span>
          {action.toCategoryName}
        </span>
      </div>

      {action.installments > 1 && (
        <p className="text-muted-foreground">A mudança vale para todas as {action.installments} parcelas.</p>
      )}

      {action.failureMessage ? (
        <p role="alert" className="flex items-start gap-1.5 text-destructive">
          <AlertCircle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
          <span>{action.failureMessage}</span>
        </p>
      ) : status === "Confirmed" ? (
        <p className="flex items-center gap-1.5 text-emerald-700 dark:text-emerald-400">
          <Check className="size-3.5" aria-hidden />
          Categoria alterada.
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

      {canDecide && (
        <div className="flex flex-wrap items-center gap-2 pt-1">
          <Button size="sm" disabled={isBusy} onClick={() => confirm.mutate(action.id)}>
            {confirm.isPending && <Loader2 className="animate-spin" aria-hidden />}
            Confirmar
          </Button>
          <Button size="sm" variant="outline" disabled={isBusy} onClick={() => cancel.mutate(action.id)}>
            {cancel.isPending && <Loader2 className="animate-spin" aria-hidden />}
            Cancelar
          </Button>
          <span className="text-muted-foreground">Confirme até {formatTime(action.expiresAt)}.</span>
        </div>
      )}
    </div>
  );
}
