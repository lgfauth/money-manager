"use client";

import { Sparkles } from "lucide-react";
import { useIsPremium } from "@/hooks/use-subscription";
import { useAssistantChat, useAssistantQuota } from "@/hooks/use-assistant";
import { useAssistantStore } from "@/stores/assistant-store";
import { AssistantPanel } from "./assistant-panel";

/**
 * Botão fixo do assistente e o painel lateral. Aparece só para premium ativo com o assistente
 * ligado; com o teto de custo atingido, o botão continua e o painel explica a indisponibilidade.
 * No celular fica acima do botão de novo lançamento, sem cobrir o de comprovante.
 */
export function AssistantLauncher() {
  const isPremium = useIsPremium();
  const quota = useAssistantQuota(isPremium);
  const isOpen = useAssistantStore((state) => state.isOpen);
  const setOpen = useAssistantStore((state) => state.setOpen);
  const { isSending, startNewConversation } = useAssistantChat();

  if (!isPremium || !quota.data || quota.data.unavailableReason === "disabled") {
    // Desligado durante o uso: o painel aberto continua mostrando a indisponibilidade
    return isOpen && isPremium ? (
      <AssistantPanel open onOpenChange={setOpen} quota={quota.data} isQuotaLoading={quota.isLoading} />
    ) : null;
  }

  const open = () => {
    // Cada abertura começa uma conversa nova (o histórico entra na próxima etapa)
    if (!isSending) startNewConversation();
    setOpen(true);
    void quota.refetch();
  };

  return (
    <>
      <button
        type="button"
        onClick={open}
        aria-label="Abrir assistente financeiro"
        title="Assistente financeiro"
        className="fixed right-4 bottom-[9.5rem] z-50 flex h-12 w-12 items-center justify-center rounded-full bg-primary text-primary-foreground shadow-lg transition-transform active:scale-95 md:right-6 md:bottom-6 md:h-14 md:w-14"
      >
        <Sparkles className="size-5 md:size-6" aria-hidden />
      </button>
      <AssistantPanel
        open={isOpen}
        onOpenChange={setOpen}
        quota={quota.data}
        isQuotaLoading={quota.isLoading}
      />
    </>
  );
}
