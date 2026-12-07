import { create } from "zustand";
import { useMoneyPrivacyStore } from "@/stores/money-privacy-store";
import { useInvoiceImportDraftStore } from "@/stores/invoice-import-draft-store";
import { useStatementImportDraftStore } from "@/stores/statement-import-draft-store";
import { requestSessionRefresh } from "@/lib/session-refresh";
import type { CurrentUserDto } from "@/types/api";

// Dados do usuário da sessão; a situação da confirmação de e-mail só vem de /api/auth/me
type DecodedUser = CurrentUserDto;

interface AuthState {
  user: DecodedUser | null;
  token: string | null;
  isAuthenticated: boolean;
  isHydrated: boolean;
  // A API recusou uma requisição com 403 email_not_confirmed: o dashboard mostra a tela de bloqueio
  emailConfirmationRequired: boolean;
  setEmailConfirmationRequired: (required: boolean) => void;
  login: (user: DecodedUser, token?: string) => void;
  logout: () => void;
  hydrate: () => Promise<void>;
  // Relê /api/auth/me (ex.: e-mail confirmado ou trocado) sem mexer na sessão nem nas preferências
  refreshUser: () => Promise<void>;
  // Troca o token da sessão depois de uma renovação, sem mexer no usuário nem nas preferências
  setSessionToken: (token: string | null) => void;
}

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "";

const SESSION_TOKEN_KEY = "mm_session_token";

function readSessionToken(): string | null {
  if (typeof window === "undefined") return null;
  try {
    return sessionStorage.getItem(SESSION_TOKEN_KEY);
  } catch {
    return null;
  }
}

function writeSessionToken(token: string): void {
  if (typeof window === "undefined") return;
  try {
    sessionStorage.setItem(SESSION_TOKEN_KEY, token);
  } catch {
    // sessionStorage indisponível (ex: modo privado em alguns browsers)
  }
}

function clearSessionToken(): void {
  if (typeof window === "undefined") return;
  try {
    sessionStorage.removeItem(SESSION_TOKEN_KEY);
  } catch {
    // ignora falha silenciosa
  }
}

export const useAuthStore = create<AuthState>((set, get) => ({
  user: null,
  token: null,
  isAuthenticated: false,
  isHydrated: false,
  emailConfirmationRequired: false,

  setEmailConfirmationRequired: (required: boolean) => {
    if (get().emailConfirmationRequired !== required) set({ emailConfirmationRequired: required });
  },

  login: (user: DecodedUser, token?: string) => {
    if (token) writeSessionToken(token);
    useMoneyPrivacyStore.getState().setHideMoneyValues(true);
    useInvoiceImportDraftStore.getState().ensureOwner(user.id);
    useStatementImportDraftStore.getState().ensureOwner(user.id);
    set({ user, token: token ?? null, isAuthenticated: true, isHydrated: true, emailConfirmationRequired: false });
  },

  logout: () => {
    clearSessionToken();
    useMoneyPrivacyStore.getState().setHideMoneyValues(true);
    // Rascunhos de revisão têm descrições e valores da fatura e do extrato: não ficam no navegador
    useInvoiceImportDraftStore.getState().clearAll();
    useStatementImportDraftStore.getState().clearAll();
    set({ user: null, token: null, isAuthenticated: false, emailConfirmationRequired: false });
  },

  setSessionToken: (token: string | null) => {
    if (token) writeSessionToken(token);
    else clearSessionToken();
    set({ token });
  },

  refreshUser: async () => {
    const { isAuthenticated, token } = get();
    if (!isAuthenticated) return;

    try {
      const res = await fetch(`${API_URL}/api/auth/me`, {
        credentials: "include",
        headers: token ? { Authorization: `Bearer ${token}` } : {},
      });
      if (!res.ok) return;

      const user: DecodedUser = await res.json();
      // A sessão pode ter sido encerrada (ou trocada) enquanto a resposta chegava
      const current = get();
      if (current.isAuthenticated && current.user?.id === user.id) {
        // E-mail confirmado (aqui, em outra aba ou em outro aparelho): sai do bloqueio sem novo login
        set(user.emailConfirmed === true ? { user, emailConfirmationRequired: false } : { user });
      }
    } catch {
      // Sem rede: mantém os dados atuais; a próxima leitura atualiza
    }
  },

  hydrate: async () => {
    // Recupera o token da sessão (persiste durante a navegação na mesma aba)
    let token = readSessionToken();

    const fetchMe = (bearer: string | null) =>
      fetch(`${API_URL}/api/auth/me`, {
        credentials: "include",
        headers: bearer ? { Authorization: `Bearer ${bearer}` } : {},
      });

    try {
      let res = await fetchMe(token);

      // Access token vencido (ou nova aba depois do vencimento): renova pelo cookie de renovação
      // e consulta de novo, antes de encerrar a sessão
      if (res.status === 401) {
        const refreshed = await requestSessionRefresh();
        if (refreshed) {
          token = refreshed.token;
          res = await fetchMe(token);
        }
      }

      if (res.ok) {
        const user: DecodedUser = await res.json();
        if (token) writeSessionToken(token);
        else clearSessionToken();
        useMoneyPrivacyStore.getState().setHideMoneyValues(true);
        useInvoiceImportDraftStore.getState().ensureOwner(user.id);
        useStatementImportDraftStore.getState().ensureOwner(user.id);
        // Sessão lida de novo: o bloqueio volta só se a API recusar outra requisição
        set({ user, token, isAuthenticated: true, isHydrated: true, emailConfirmationRequired: false });
      } else {
        clearSessionToken();
        useMoneyPrivacyStore.getState().setHideMoneyValues(true);
        set((state) =>
          state.isAuthenticated
            ? { isHydrated: true }
            : { user: null, token: null, isAuthenticated: false, isHydrated: true }
        );
      }
    } catch {
      clearSessionToken();
      useMoneyPrivacyStore.getState().setHideMoneyValues(true);
      set((state) =>
        state.isAuthenticated
          ? { isHydrated: true }
          : { user: null, token: null, isAuthenticated: false, isHydrated: true }
      );
    }
  },
}));
