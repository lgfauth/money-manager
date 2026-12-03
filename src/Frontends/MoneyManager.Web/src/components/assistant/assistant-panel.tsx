"use client";

import { useEffect, useRef, useState } from "react";
import { ArrowLeft, History, Loader2, MessageSquarePlus, SendHorizontal, Sparkles } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Textarea } from "@/components/ui/textarea";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import {
  ASSISTANT_MAX_QUESTION_LENGTH,
  useAcceptAssistantConsent,
  useAssistantChat,
} from "@/hooks/use-assistant";
import { formatQuotaReset } from "@/lib/assistant-display";
import { useAssistantStore } from "@/stores/assistant-store";
import type { AssistantQuotaDto } from "@/types/assistant";
import { AssistantConsent } from "./assistant-consent";
import { AssistantConversationList } from "./assistant-conversation-list";
import { AssistantMessageItem } from "./assistant-message-item";

/** Perguntas prontas, as do documento de origem da especificação 009. */
export const ASSISTANT_SUGGESTIONS = [
  "Quanto gastei com iFood em outubro?",
  "Quais foram minhas 5 maiores despesas este mês?",
  "Gastei mais com mercado em outubro ou setembro?",
  "Quanto está a fatura do cartão e quando vence?",
  "Qual meu saldo somado em todas as contas?",
  "Tem alguma assinatura que eu pago todo mês?",
];

const UNAVAILABLE_MESSAGES: Record<string, string> = {
  disabled: "O assistente está indisponível no momento. Tente novamente mais tarde.",
  cost_cap_reached:
    "O assistente atingiu o limite de uso deste mês e volta no dia 1º do próximo mês.",
};

interface AssistantPanelProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  quota: AssistantQuotaDto | undefined;
  isQuotaLoading: boolean;
}

export function AssistantPanel({ open, onOpenChange, quota, isQuotaLoading }: AssistantPanelProps) {
  const { messages, isSending, send, startNewConversation } = useAssistantChat();
  const view = useAssistantStore((state) => state.view);
  const setView = useAssistantStore((state) => state.setView);
  const conversationId = useAssistantStore((state) => state.conversationId);
  const acceptConsent = useAcceptAssistantConsent();
  const [question, setQuestion] = useState("");
  const scrollRef = useRef<HTMLDivElement>(null);
  const anchorRef = useRef<HTMLDivElement>(null);
  const anchoredKeyRef = useRef<string | null>(null);
  const expectedScrollTopRef = useRef<number | null>(null);
  const userScrolledRef = useRef(false);

  // Âncora: a última resposta do assistente (ou a última mensagem, se ainda não houver resposta)
  let anchorIndex = messages.length - 1;
  for (let index = messages.length - 1; index >= 0; index--) {
    if (messages[index].role === "assistant") {
      anchorIndex = index;
      break;
    }
  }
  const anchorMessage = anchorIndex >= 0 ? messages[anchorIndex] : undefined;
  const anchorKey = anchorMessage?.id ?? null;
  const isAnswerStreaming = anchorMessage?.status === "streaming";

  // Mantém o topo da última resposta no alto do painel, para a leitura começar do início dela
  // (e não do fim, onde ficam tabelas e cartões de confirmação). Vale para a resposta nova, que
  // vai descendo enquanto chega, e para a conversa reaberta. Se o usuário rolar, o painel para de
  // se mover sozinho até a próxima pergunta.
  useEffect(() => {
    const container = scrollRef.current;
    const anchor = anchorRef.current;
    if (!container || !anchor || !anchorKey) {
      // Lista fora da tela (histórico, carregando): ao voltar, ancora de novo
      anchoredKeyRef.current = null;
      return;
    }

    const isNewAnchor = anchoredKeyRef.current !== anchorKey;
    if (isNewAnchor) userScrolledRef.current = false;
    if (!isNewAnchor && (!isAnswerStreaming || userScrolledRef.current)) return;

    anchoredKeyRef.current = anchorKey;
    const offset = anchor.getBoundingClientRect().top - container.getBoundingClientRect().top;
    container.scrollTop += offset - 16;
    expectedScrollTopRef.current = container.scrollTop;
  }, [open, messages, view, anchorKey, isAnswerStreaming]);

  // Rolagem que o painel não fez (roda do mouse, toque, teclado, barra) é do usuário
  const handleScroll = () => {
    const container = scrollRef.current;
    const expected = expectedScrollTopRef.current;
    if (!container || expected === null) return;
    if (Math.abs(container.scrollTop - expected) > 2) userScrolledRef.current = true;
  };

  const close = () => onOpenChange(false);
  const remaining = quota?.remaining ?? 0;
  const quotaExhausted = !!quota && remaining <= 0;
  const tooLong = question.trim().length > ASSISTANT_MAX_QUESTION_LENGTH;
  const canSend = !!quota?.isAvailable && quota.consentAccepted && !quotaExhausted && !isSending;

  const submit = (text: string) => {
    if (!canSend || !text.trim() || text.trim().length > ASSISTANT_MAX_QUESTION_LENGTH) return;
    setQuestion("");
    void send(text);
  };

  const renderBody = () => {
    if (isQuotaLoading || !quota) {
      return (
        <div className="flex flex-1 items-center justify-center p-6">
          <Loader2 className="size-6 animate-spin text-muted-foreground" aria-label="Carregando" />
        </div>
      );
    }

    if (!quota.isAvailable) {
      return (
        <div className="flex flex-1 items-center justify-center p-6 text-center text-sm text-muted-foreground">
          {UNAVAILABLE_MESSAGES[quota.unavailableReason ?? "disabled"] ?? UNAVAILABLE_MESSAGES.disabled}
        </div>
      );
    }

    if (!quota.consentAccepted) {
      return (
        <div className="flex-1 overflow-y-auto">
          <AssistantConsent
            version={quota.consentVersion}
            isSubmitting={acceptConsent.isPending}
            onAccept={() => acceptConsent.mutate(quota.consentVersion)}
          />
        </div>
      );
    }

    if (view === "history") {
      return <AssistantConversationList currentConversationId={conversationId} />;
    }

    return (
      <div ref={scrollRef} onScroll={handleScroll} className="flex-1 space-y-4 overflow-y-auto p-4">
        {messages.length === 0 ? (
          <div className="space-y-3">
            <p className="text-sm text-muted-foreground">
              Pergunte sobre seus gastos, receitas, saldos, faturas e categorias. Algumas ideias:
            </p>
            <div className="flex flex-wrap gap-2">
              {ASSISTANT_SUGGESTIONS.map((suggestion) => (
                <button
                  key={suggestion}
                  type="button"
                  disabled={!canSend}
                  onClick={() => submit(suggestion)}
                  className="rounded-full border px-3 py-1.5 text-left text-xs transition-colors hover:bg-muted disabled:opacity-50"
                >
                  {suggestion}
                </button>
              ))}
            </div>
          </div>
        ) : (
          messages.map((message, index) => (
            <div key={message.id} ref={index === anchorIndex ? anchorRef : undefined}>
              <AssistantMessageItem message={message} onNavigate={close} />
            </div>
          ))
        )}
      </div>
    );
  };

  const isReady = !!quota?.isAvailable && quota.consentAccepted;
  const showComposer = isReady && view === "chat";

  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent side="right" className="w-full gap-0 p-0 sm:max-w-md data-[side=right]:w-full data-[side=right]:sm:max-w-md">
        <SheetHeader className="border-b pr-12">
          <div className="flex items-center gap-2">
            <Sparkles className="size-4 text-primary" aria-hidden />
            <SheetTitle>Assistente</SheetTitle>
            <Badge variant="secondary">Beta</Badge>
          </div>
          <SheetDescription>
            {!isReady
              ? "Suas finanças em linguagem natural"
              : view === "history"
                ? "Suas conversas anteriores"
                : `${remaining} de ${quota.dailyQuota} perguntas restantes hoje`}
          </SheetDescription>
          {isReady && (
            <div className="absolute top-3 right-12 flex items-center gap-1">
              {view === "chat" ? (
                <Button
                  variant="ghost"
                  size="sm"
                  onClick={() => setView("history")}
                  aria-label="Conversas anteriores"
                  title="Conversas anteriores"
                >
                  <History aria-hidden />
                  <span className="hidden sm:inline">Conversas</span>
                </Button>
              ) : (
                <Button variant="ghost" size="sm" onClick={() => setView("chat")} aria-label="Voltar à conversa">
                  <ArrowLeft aria-hidden />
                  <span className="hidden sm:inline">Voltar</span>
                </Button>
              )}
              {(messages.length > 0 || view === "history") && (
                <Button
                  variant="ghost"
                  size="sm"
                  onClick={startNewConversation}
                  aria-label="Nova conversa"
                  title="Nova conversa"
                >
                  <MessageSquarePlus aria-hidden />
                  <span className="hidden sm:inline">Nova</span>
                </Button>
              )}
            </div>
          )}
        </SheetHeader>

        {renderBody()}

        {showComposer && (
          <div className="space-y-2 border-t p-3">
            {quotaExhausted ? (
              <p className="rounded-lg bg-muted px-3 py-2 text-xs text-muted-foreground">
                Você já usou as {quota.dailyQuota} perguntas de hoje. A cota renova às{" "}
                {formatQuotaReset(quota.resetsAt)} (horário de Brasília).
              </p>
            ) : (
              <form
                className="flex items-end gap-2"
                onSubmit={(event) => {
                  event.preventDefault();
                  submit(question);
                }}
              >
                <Textarea
                  value={question}
                  onChange={(event) => setQuestion(event.target.value)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" && !event.shiftKey) {
                      event.preventDefault();
                      submit(question);
                    }
                  }}
                  placeholder={isSending ? "Aguarde a resposta..." : "Pergunte sobre suas finanças"}
                  aria-label="Pergunta para o assistente"
                  aria-invalid={tooLong}
                  disabled={isSending}
                  rows={1}
                  className="max-h-32 min-h-10 resize-none"
                />
                <Button
                  type="submit"
                  size="icon-lg"
                  disabled={!canSend || !question.trim() || tooLong}
                  aria-label="Enviar pergunta"
                >
                  {isSending ? <Loader2 className="animate-spin" aria-hidden /> : <SendHorizontal aria-hidden />}
                </Button>
              </form>
            )}
            {tooLong && (
              <p className="text-xs text-destructive">
                A pergunta deve ter no máximo {ASSISTANT_MAX_QUESTION_LENGTH} caracteres.
              </p>
            )}
            <p className="text-center text-[11px] text-muted-foreground">
              O assistente pode errar. Confira valores importantes.
            </p>
          </div>
        )}
      </SheetContent>
    </Sheet>
  );
}
