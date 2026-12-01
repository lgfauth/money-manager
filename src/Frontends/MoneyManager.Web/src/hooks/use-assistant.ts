"use client";

import { useCallback } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { apiClient } from "@/lib/api-client";
import { ApiClientError, getApiErrorMessage } from "@/lib/api-errors";
import { queryKeys } from "@/lib/query-client";
import { streamAssistantQuestion } from "@/lib/assistant-stream";
import { useAssistantStore } from "@/stores/assistant-store";
import type {
  AssistantChatMessage,
  AssistantQuotaDto,
  AssistantStreamEvent,
} from "@/types/assistant";

/** Tamanho máximo da pergunta (Assistant:MaxQuestionLength na API). */
export const ASSISTANT_MAX_QUESTION_LENGTH = 500;

const CONNECTION_LOST_MESSAGE = "A conexão caiu antes do fim da resposta. Tente novamente.";

/** Cota do dia, disponibilidade e consentimento. Só é consultada para usuários premium. */
export function useAssistantQuota(enabled: boolean) {
  return useQuery({
    queryKey: queryKeys.assistantQuota,
    queryFn: () => apiClient.get<AssistantQuotaDto>("/api/assistant/quota"),
    enabled,
    staleTime: 60 * 1000,
    // 403 (sem premium) não melhora com nova tentativa
    retry: (failureCount, error) =>
      !(error instanceof ApiClientError && error.statusCode === 403) && failureCount < 1,
  });
}

/** Aceite do consentimento do assistente na versão exibida. */
export function useAcceptAssistantConsent() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (version: string) =>
      apiClient.post<AssistantQuotaDto>("/api/assistant/consent", { version }),
    onSuccess: (quota) => {
      queryClient.setQueryData(queryKeys.assistantQuota, quota);
    },
    onError: (error) => {
      // Versão do termo mudou na tela: recarrega a cota para mostrar a versão atual
      queryClient.invalidateQueries({ queryKey: queryKeys.assistantQuota });
      toast.error(getApiErrorMessage(error, "Não foi possível registrar o aceite. Tente novamente."));
    },
  });
}

let activeRequest: AbortController | null = null;

function newId() {
  return typeof crypto !== "undefined" && "randomUUID" in crypto
    ? crypto.randomUUID()
    : `${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

/**
 * Conversa do painel: envia a pergunta em streaming e aplica os eventos (ferramentas, texto,
 * fim e erro) à mensagem da resposta. Erro no meio do stream mantém o texto já recebido.
 */
export function useAssistantChat() {
  const queryClient = useQueryClient();
  const messages = useAssistantStore((state) => state.messages);
  const isSending = useAssistantStore((state) => state.isSending);

  const startNewConversation = useCallback(() => {
    activeRequest?.abort();
    activeRequest = null;
    useAssistantStore.getState().resetConversation();
  }, []);

  const send = useCallback(
    async (rawQuestion: string) => {
      const store = useAssistantStore.getState();
      const question = rawQuestion.trim();
      if (!question || store.isSending) return;

      const answerId = newId();
      store.addMessage({
        id: newId(),
        role: "user",
        text: question,
        status: "ok",
        tools: [],
        displayBlocks: [],
      });
      store.addMessage({
        id: answerId,
        role: "assistant",
        text: "",
        status: "streaming",
        tools: [],
        displayBlocks: [],
      });
      store.setSending(true);

      const controller = new AbortController();
      activeRequest = controller;
      const update = (change: (message: AssistantChatMessage) => AssistantChatMessage) =>
        useAssistantStore.getState().updateMessage(answerId, change);
      let finished = false;

      const handleEvent = (streamEvent: AssistantStreamEvent) => {
        switch (streamEvent.event) {
          case "tool_start": {
            const { toolUseId, label } = streamEvent.data;
            update((message) => ({
              ...message,
              tools: [...message.tools, { toolUseId, label, isRunning: true, isSuccess: false }],
            }));
            break;
          }
          case "tool_end": {
            const { toolUseId, isSuccess, display } = streamEvent.data;
            update((message) => ({
              ...message,
              tools: message.tools.map((tool) =>
                tool.toolUseId === toolUseId ? { ...tool, isRunning: false, isSuccess } : tool
              ),
              displayBlocks: display ? [...message.displayBlocks, display] : message.displayBlocks,
            }));
            break;
          }
          case "text_delta": {
            const { text } = streamEvent.data;
            update((message) => ({ ...message, text: message.text + text }));
            break;
          }
          case "done": {
            finished = true;
            const { conversationId, messageId, status, remainingQuota } = streamEvent.data;
            useAssistantStore.getState().setConversationId(conversationId);
            update((message) => ({
              ...message,
              messageId,
              status: status === "Refused" ? "refused" : "ok",
              tools: message.tools.map((tool) => ({ ...tool, isRunning: false })),
            }));
            queryClient.setQueryData<AssistantQuotaDto>(queryKeys.assistantQuota, (quota) =>
              quota
                ? { ...quota, remaining: remainingQuota, used: Math.max(quota.dailyQuota - remainingQuota, 0) }
                : quota
            );
            break;
          }
          case "error": {
            finished = true;
            const { conversationId, messageId, message: errorMessage } = streamEvent.data;
            if (conversationId) useAssistantStore.getState().setConversationId(conversationId);
            update((message) => ({
              ...message,
              messageId: messageId ?? undefined,
              status: "error",
              errorMessage,
              tools: message.tools.map((tool) => ({ ...tool, isRunning: false })),
            }));
            break;
          }
        }
      };

      try {
        await streamAssistantQuestion({
          question,
          conversationId: store.conversationId,
          signal: controller.signal,
          onEvent: handleEvent,
        });

        if (!finished) {
          update((message) => ({
            ...message,
            status: "error",
            errorMessage: CONNECTION_LOST_MESSAGE,
            tools: message.tools.map((tool) => ({ ...tool, isRunning: false })),
          }));
        }
      } catch (error) {
        // Nova conversa iniciada no meio da resposta: a mensagem já saiu da tela
        if (controller.signal.aborted) return;

        const statusCode = error instanceof ApiClientError ? error.statusCode : undefined;
        const errorMessage =
          statusCode === undefined
            ? CONNECTION_LOST_MESSAGE
            : getApiErrorMessage(error, "Não consegui responder agora. Tente novamente em instantes.");
        update((message) => ({
          ...message,
          status: "error",
          errorMessage,
          tools: message.tools.map((tool) => ({ ...tool, isRunning: false })),
        }));

        // Cota esgotada, consentimento, indisponibilidade ou premium revogado: o painel muda de estado
        if (statusCode === 403) queryClient.invalidateQueries({ queryKey: queryKeys.subscription });
        if (statusCode && [403, 428, 429, 503].includes(statusCode)) {
          queryClient.invalidateQueries({ queryKey: queryKeys.assistantQuota });
        }
      } finally {
        if (activeRequest === controller) {
          activeRequest = null;
          useAssistantStore.getState().setSending(false);
        }
      }
    },
    [queryClient]
  );

  return { messages, isSending, send, startNewConversation };
}
