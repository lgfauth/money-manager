"use client";

import { useCallback } from "react";
import {
  type InfiniteData,
  useInfiniteQuery,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { toast } from "sonner";
import { apiClient } from "@/lib/api-client";
import { ApiClientError, getApiErrorMessage } from "@/lib/api-errors";
import { invalidateFinancialSummaries, queryKeys } from "@/lib/query-client";
import { streamAssistantQuestion } from "@/lib/assistant-stream";
import { normalizeAction, toChatMessages } from "@/lib/assistant-display";
import { useAssistantStore } from "@/stores/assistant-store";
import type {
  AssistantChatMessage,
  AssistantConversationDto,
  AssistantConversationHistoryDto,
  AssistantFeedbackDto,
  AssistantFeedbackRequestDto,
  AssistantPendingActionDto,
  ConfirmAssistantActionRequestDto,
  AssistantQuotaDto,
  AssistantStreamEvent,
} from "@/types/assistant";
import type { PaginatedResponse } from "@/types/transaction";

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

/** Cancela a pergunta em andamento, se houver (nova conversa ou outra conversa aberta). */
function abortActiveRequest() {
  activeRequest?.abort();
  activeRequest = null;
}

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
    abortActiveRequest();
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
        actions: [],
      });
      store.addMessage({
        id: answerId,
        role: "assistant",
        text: "",
        status: "streaming",
        tools: [],
        displayBlocks: [],
        actions: [],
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
          case "pending_action": {
            const { action } = streamEvent.data;
            update((message) => ({ ...message, actions: [...message.actions, normalizeAction(action)] }));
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
            // Conversa nova ou com nova mensagem: muda a ordem da lista
            queryClient.invalidateQueries({ queryKey: queryKeys.assistantConversations });
            break;
          }
          case "error": {
            finished = true;
            const { conversationId, messageId, message: errorMessage } = streamEvent.data;
            if (conversationId) {
              useAssistantStore.getState().setConversationId(conversationId);
              queryClient.invalidateQueries({ queryKey: queryKeys.assistantConversations });
            }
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

const CONVERSATIONS_PAGE_SIZE = 20;

/** Conversas anteriores, da mais recente para a mais antiga, carregadas de 20 em 20. */
export function useAssistantConversations(enabled: boolean) {
  return useInfiniteQuery({
    queryKey: queryKeys.assistantConversations,
    queryFn: ({ pageParam }) =>
      apiClient.get<PaginatedResponse<AssistantConversationDto>>(
        `/api/assistant/conversations?page=${pageParam}&pageSize=${CONVERSATIONS_PAGE_SIZE}`
      ),
    initialPageParam: 1,
    getNextPageParam: (lastPage) => (lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined),
    enabled,
    staleTime: 30 * 1000,
  });
}

type ConversationPages = InfiniteData<PaginatedResponse<AssistantConversationDto>>;

let latestOpenRequest = 0;

/**
 * Reabre uma conversa do histórico no painel: busca as mensagens (sempre atualizadas, para trazer
 * avaliações feitas depois) e cancela a pergunta em andamento, como "Nova conversa".
 */
export function useOpenAssistantConversation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (conversationId: string) => {
      const request = ++latestOpenRequest;
      const history = await queryClient.fetchQuery({
        queryKey: queryKeys.assistantConversationMessages(conversationId),
        queryFn: () =>
          apiClient.get<AssistantConversationHistoryDto>(
            `/api/assistant/conversations/${encodeURIComponent(conversationId)}/messages`
          ),
        staleTime: 0,
      });
      return { history, request };
    },
    onSuccess: ({ history, request }) => {
      // Dois cliques seguidos: vale a última conversa escolhida
      if (request !== latestOpenRequest) return;
      abortActiveRequest();
      useAssistantStore
        .getState()
        .loadConversation(history.conversation.id, toChatMessages(history.messages));
    },
    onError: (error) => {
      // Excluída em outra aba: a lista sai de sincronia
      if (error instanceof ApiClientError && error.statusCode === 404) {
        queryClient.invalidateQueries({ queryKey: queryKeys.assistantConversations });
      }
      toast.error(getApiErrorMessage(error, "Não foi possível abrir a conversa."));
    },
  });
}

/** Renomeia uma conversa e atualiza a lista sem recarregar a página. */
export function useRenameAssistantConversation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ id, title }: { id: string; title: string }) =>
      apiClient.patch<AssistantConversationDto>(
        `/api/assistant/conversations/${encodeURIComponent(id)}`,
        { title }
      ),
    onSuccess: (conversation) => {
      queryClient.setQueryData<ConversationPages>(queryKeys.assistantConversations, (data) =>
        data
          ? {
              ...data,
              pages: data.pages.map((page) => ({
                ...page,
                items: page.items.map((item) => (item.id === conversation.id ? conversation : item)),
              })),
            }
          : data
      );
      toast.success("Conversa renomeada.");
    },
    onError: (error) => {
      queryClient.invalidateQueries({ queryKey: queryKeys.assistantConversations });
      toast.error(getApiErrorMessage(error, "Não foi possível renomear a conversa."));
    },
  });
}

/** Exclui uma conversa. Se ela estiver aberta no painel, o painel passa a uma conversa nova. */
export function useDeleteAssistantConversation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: string) =>
      apiClient.delete<void>(`/api/assistant/conversations/${encodeURIComponent(id)}`),
    onSuccess: (_, id) => {
      const store = useAssistantStore.getState();
      if (store.conversationId === id) {
        abortActiveRequest();
        store.resetConversation();
        store.setView("history");
      }
      queryClient.removeQueries({ queryKey: queryKeys.assistantConversationMessages(id) });
      queryClient.invalidateQueries({ queryKey: queryKeys.assistantConversations });
      toast.success("Conversa excluída.");
    },
    onError: (error) => {
      queryClient.invalidateQueries({ queryKey: queryKeys.assistantConversations });
      toast.error(getApiErrorMessage(error, "Não foi possível excluir a conversa."));
    },
  });
}

/** Grava ou troca a avaliação (👍/👎) de uma resposta e a marca na conversa aberta. */
export function useAssistantFeedback() {
  return useMutation({
    mutationFn: ({ messageId, ...request }: AssistantFeedbackRequestDto & { messageId: string }) =>
      apiClient.post<AssistantFeedbackDto>(
        `/api/assistant/messages/${encodeURIComponent(messageId)}/feedback`,
        request
      ),
    onSuccess: (feedback) => {
      const store = useAssistantStore.getState();
      const target = store.messages.find((message) => message.messageId === feedback.messageId);
      if (target) store.updateMessage(target.id, (message) => ({ ...message, feedback }));
    },
    onError: (error) => {
      toast.error(getApiErrorMessage(error, "Não foi possível registrar a avaliação."));
    },
  });
}

/** Troca o cartão de confirmação na conversa aberta, onde quer que ele esteja. */
function updateAction(
  actionId: string,
  change: (action: AssistantChatMessage["actions"][number]) => AssistantChatMessage["actions"][number]
) {
  const store = useAssistantStore.getState();
  const target = store.messages.find((message) => message.actions.some((action) => action.id === actionId));
  if (!target) return;
  store.updateMessage(target.id, (message) => ({
    ...message,
    actions: message.actions.map((action) => (action.id === actionId ? change(action) : action)),
  }));
}

type ActionDecision = "confirm" | "cancel";

/** Proposta a decidir; num lote, transactionIds escolhe as transações a confirmar (sem a lista, todas). */
export interface AssistantActionDecisionVariables {
  actionId: string;
  transactionIds?: string[];
}

/** Mensagem do aviso depois de confirmar: uma categoria ou o total aplicado do lote. */
function confirmationToast(action: AssistantPendingActionDto) {
  if (action.type !== "RecategorizeBatch") {
    toast.success("Categoria alterada.");
    return;
  }

  const applied = action.items.filter((item) => item.status === "Applied").length;
  if (applied === 0) toast.error("Nenhuma categoria foi alterada.");
  else toast.success(applied === 1 ? "1 categoria alterada." : `${applied} categorias alteradas.`);
}

function useAssistantActionDecision(decision: ActionDecision) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ actionId, transactionIds }: AssistantActionDecisionVariables) => {
      const body: ConfirmAssistantActionRequestDto | undefined =
        decision === "confirm" && transactionIds ? { transactionIds } : undefined;
      return apiClient.post<AssistantPendingActionDto>(
        `/api/assistant/actions/${encodeURIComponent(actionId)}/${decision}`,
        body
      );
    },
    onSuccess: (response) => {
      const action = normalizeAction(response);
      updateAction(action.id, () => action);
      if (decision === "confirm" && action.status === "Confirmed") {
        // A categoria mudou: listas, faturas, painel e relatórios precisam recarregar
        queryClient.invalidateQueries({ queryKey: ["transactions"] });
        queryClient.invalidateQueries({ queryKey: ["credit-card-transactions"] });
        queryClient.invalidateQueries({ queryKey: queryKeys.creditCards });
        invalidateFinancialSummaries(queryClient);
        confirmationToast(action);
      }
    },
    onError: (error, { actionId }) => {
      const statusCode = error instanceof ApiClientError ? error.statusCode : undefined;
      if (statusCode === 403) queryClient.invalidateQueries({ queryKey: queryKeys.subscription });

      // Expirada, cancelada, já aplicada ou transação alterada: o cartão mostra o motivo e fecha
      if (statusCode === 404 || statusCode === 409) {
        const failureMessage = getApiErrorMessage(error, "Esta proposta não pode mais ser concluída.");
        updateAction(actionId, (action) => ({ ...action, failureMessage }));
        return;
      }

      toast.error(
        getApiErrorMessage(
          error,
          decision === "confirm"
            ? "Não foi possível aplicar a mudança. Tente novamente."
            : "Não foi possível cancelar. Tente novamente."
        )
      );
    },
  });
}

/** Confirma a alteração proposta pelo assistente; só aqui a categoria é gravada. */
export function useConfirmAssistantAction() {
  return useAssistantActionDecision("confirm");
}

/** Cancela a alteração proposta pelo assistente; nada é gravado. */
export function useCancelAssistantAction() {
  return useAssistantActionDecision("cancel");
}
