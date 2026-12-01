"use client";

import { useEffect, useRef, useState } from "react";
import { Loader2, MessageSquarePlus, SendHorizontal, Sparkles } from "lucide-react";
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
import type { AssistantQuotaDto } from "@/types/assistant";
import { AssistantConsent } from "./assistant-consent";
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
  const acceptConsent = useAcceptAssistantConsent();
  const [question, setQuestion] = useState("");
  const scrollRef = useRef<HTMLDivElement>(null);

  // Acompanha o texto que chega aos poucos
  useEffect(() => {
    const element = scrollRef.current;
    if (element) element.scrollTop = element.scrollHeight;
  }, [messages]);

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

    return (
      <div ref={scrollRef} className="flex-1 space-y-4 overflow-y-auto p-4">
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
          messages.map((message) => (
            <AssistantMessageItem key={message.id} message={message} onNavigate={close} />
          ))
        )}
      </div>
    );
  };

  const showComposer = !!quota?.isAvailable && quota.consentAccepted;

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
            {quota?.isAvailable && quota.consentAccepted
              ? `${remaining} de ${quota.dailyQuota} perguntas restantes hoje`
              : "Suas finanças em linguagem natural"}
          </SheetDescription>
          {messages.length > 0 && (
            <Button
              variant="ghost"
              size="sm"
              className="absolute top-3 right-12"
              onClick={startNewConversation}
            >
              <MessageSquarePlus aria-hidden />
              Nova conversa
            </Button>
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
