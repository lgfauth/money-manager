import { create } from "zustand";
import type { AssistantChatMessage, AssistantPanelView } from "@/types/assistant";

interface AssistantState {
  isOpen: boolean;
  /** Tela do painel: a conversa atual ou a lista de conversas anteriores. */
  view: AssistantPanelView;
  /** Conversa atual; nula até a primeira resposta criar a conversa na API. */
  conversationId: string | null;
  messages: AssistantChatMessage[];
  isSending: boolean;
  setOpen: (open: boolean) => void;
  setView: (view: AssistantPanelView) => void;
  /** Limpa a conversa do painel; a próxima pergunta cria uma conversa nova. */
  resetConversation: () => void;
  /** Mostra uma conversa do histórico; a próxima pergunta continua nela. */
  loadConversation: (conversationId: string, messages: AssistantChatMessage[]) => void;
  setConversationId: (conversationId: string) => void;
  setSending: (isSending: boolean) => void;
  addMessage: (message: AssistantChatMessage) => void;
  updateMessage: (id: string, update: (message: AssistantChatMessage) => AssistantChatMessage) => void;
}

export const useAssistantStore = create<AssistantState>((set) => ({
  isOpen: false,
  view: "chat",
  conversationId: null,
  messages: [],
  isSending: false,

  setOpen: (open) => set({ isOpen: open }),
  setView: (view) => set({ view }),
  resetConversation: () => set({ conversationId: null, messages: [], isSending: false, view: "chat" }),
  loadConversation: (conversationId, messages) =>
    set({ conversationId, messages, isSending: false, view: "chat" }),
  setConversationId: (conversationId) => set({ conversationId }),
  setSending: (isSending) => set({ isSending }),
  addMessage: (message) => set((state) => ({ messages: [...state.messages, message] })),
  updateMessage: (id, update) =>
    set((state) => ({
      messages: state.messages.map((message) => (message.id === id ? update(message) : message)),
    })),
}));
