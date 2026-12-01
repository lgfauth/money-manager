import { create } from "zustand";
import type { AssistantChatMessage } from "@/types/assistant";

interface AssistantState {
  isOpen: boolean;
  /** Conversa atual; nula até a primeira resposta criar a conversa na API. */
  conversationId: string | null;
  messages: AssistantChatMessage[];
  isSending: boolean;
  setOpen: (open: boolean) => void;
  /** Limpa a conversa do painel; a próxima pergunta cria uma conversa nova. */
  resetConversation: () => void;
  setConversationId: (conversationId: string) => void;
  setSending: (isSending: boolean) => void;
  addMessage: (message: AssistantChatMessage) => void;
  updateMessage: (id: string, update: (message: AssistantChatMessage) => AssistantChatMessage) => void;
}

export const useAssistantStore = create<AssistantState>((set) => ({
  isOpen: false,
  conversationId: null,
  messages: [],
  isSending: false,

  setOpen: (open) => set({ isOpen: open }),
  resetConversation: () => set({ conversationId: null, messages: [], isSending: false }),
  setConversationId: (conversationId) => set({ conversationId }),
  setSending: (isSending) => set({ isSending }),
  addMessage: (message) => set((state) => ({ messages: [...state.messages, message] })),
  updateMessage: (id, update) =>
    set((state) => ({
      messages: state.messages.map((message) => (message.id === id ? update(message) : message)),
    })),
}));
