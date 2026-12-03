import { create } from "zustand";
import { createJSONStorage, persist } from "zustand/middleware";

import type { StatementReviewState } from "@/lib/statement-import";

/** Rascunhos sem alteração há mais tempo que isso são apagados ao salvar outro. */
const DRAFT_MAX_AGE_MS = 30 * 24 * 60 * 60 * 1000;

export const STATEMENT_IMPORT_DRAFT_STORAGE_KEY = "mm_statement_import_drafts";

export interface StatementImportDraft {
  /** `Version` da importação no servidor quando o rascunho foi feito. */
  version: number;
  review: StatementReviewState;
  /** ISO 8601 da última alteração. */
  savedAt: string;
}

interface StatementImportDraftState {
  /** Usuário dono dos rascunhos: outro usuário no mesmo navegador não os herda. */
  userId: string | null;
  drafts: Record<string, StatementImportDraft>;
  saveDraft: (userId: string, importId: string, version: number, review: StatementReviewState) => void;
  clearDraft: (importId: string) => void;
  clearAll: () => void;
  /** Apaga tudo se os rascunhos guardados forem de outro usuário. */
  ensureOwner: (userId: string) => void;
}

/**
 * Rascunho local da revisão da importação de extrato (seleções e edições), por importação,
 * persistido no `localStorage`. Só vale para a mesma `Version` do servidor. Apagado ao confirmar,
 * ao descartar e no logout.
 */
export const useStatementImportDraftStore = create<StatementImportDraftState>()(
  persist(
    (set) => ({
      userId: null,
      drafts: {},

      saveDraft: (userId, importId, version, review) =>
        set((state) => {
          const now = Date.now();
          const drafts: Record<string, StatementImportDraft> = {};
          // Rascunho de outro usuário não é mantido junto
          if (state.userId === userId) {
            for (const [id, draft] of Object.entries(state.drafts)) {
              if (now - Date.parse(draft.savedAt) < DRAFT_MAX_AGE_MS) drafts[id] = draft;
            }
          }
          drafts[importId] = { version, review, savedAt: new Date(now).toISOString() };
          return { userId, drafts };
        }),

      clearDraft: (importId) =>
        set((state) => {
          if (!(importId in state.drafts)) return state;
          const drafts = { ...state.drafts };
          delete drafts[importId];
          return { drafts };
        }),

      clearAll: () => set({ userId: null, drafts: {} }),

      ensureOwner: (userId) =>
        set((state) =>
          state.userId !== null && state.userId !== userId ? { userId: null, drafts: {} } : state
        ),
    }),
    {
      name: STATEMENT_IMPORT_DRAFT_STORAGE_KEY,
      storage: createJSONStorage(() => localStorage),
      partialize: (state) => ({ userId: state.userId, drafts: state.drafts }),
      version: 1,
    }
  )
);
