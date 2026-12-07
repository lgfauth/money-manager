import { useAuthStore } from "@/stores/auth-store";
import { createApiClientError } from "@/lib/api-errors";
import { refreshSession } from "@/lib/session-refresh";
import { isEmailNotConfirmedResponse } from "@/lib/email-confirmation";

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "";

async function parseResponseBody(response: Response): Promise<unknown> {
  const text = await response.text();

  if (!text) {
    return null;
  }

  const contentType = response.headers.get("content-type") ?? "";

  // Descartar respostas HTML (páginas de erro do servidor/proxy/Next.js)
  if (
    contentType.includes("text/html") ||
    text.trimStart().startsWith("<!") ||
    text.trimStart().startsWith("<html")
  ) {
    return null;
  }

  if (contentType.includes("application/json")) {
    try {
      return JSON.parse(text);
    } catch {
      return text;
    }
  }

  return text;
}

/**
 * Marca o bloqueio por e-mail não confirmado (403 `email_not_confirmed`) no auth-store, para o
 * dashboard trocar o conteúdo pela tela "Confirme seu e-mail". Não desloga nem renova a sessão.
 * Chamada também pelos envios que não passam pelo apiClient (assistente e comprovantes).
 */
export function reportEmailConfirmationRequired(status: number, body: unknown): void {
  if (isEmailNotConfirmedResponse(status, body)) {
    useAuthStore.getState().setEmailConfirmationRequired(true);
  }
}

interface PostBehavior {
  // Em endpoints que conferem a senha, o 401 da API significa senha incorreta, não sessão expirada
  keepSessionOnUnauthorized?: boolean;
}

/** 401 de sessão expirada: quem envia lança este erro para {@link sendWithSessionRefresh} renovar. */
export class SessionUnauthorizedError extends Error {
  constructor() {
    super("Sessao expirada");
    this.name = "SessionUnauthorizedError";
  }
}

// Endpoints de autenticação não renovam: o 401 deles não é de sessão vencida (e evita ciclo)
const PATHS_WITHOUT_REFRESH = ["/api/auth/login", "/api/auth/register", "/api/auth/refresh", "/api/auth/logout"];

/**
 * Envia a requisição e, se ela lançar {@link SessionUnauthorizedError}, renova a sessão e repete
 * uma única vez. Se a renovação falhar ou a repetição voltar 401, encerra a sessão como antes.
 * `send` deve ler o token do auth-store a cada chamada, para a repetição usar o token novo.
 */
export async function sendWithSessionRefresh<T>(send: () => Promise<T>, path?: string): Promise<T> {
  const tokenBeforeSend = useAuthStore.getState().token;
  try {
    return await send();
  } catch (error) {
    if (!(error instanceof SessionUnauthorizedError)) throw error;
    if (path && PATHS_WITHOUT_REFRESH.some((p) => path.startsWith(p))) expireSession();

    // Se outra requisição já renovou enquanto esta estava em andamento, só repete
    const alreadyRefreshed = useAuthStore.getState().token !== tokenBeforeSend;
    if (!alreadyRefreshed && !(await refreshSession())) expireSession();
  }

  try {
    return await send();
  } catch (error) {
    if (error instanceof SessionUnauthorizedError) expireSession();
    throw error;
  }
}

function fetchWithAuth<T>(
  path: string,
  options: RequestInit = {},
  behavior: PostBehavior = {}
): Promise<T> {
  return sendWithSessionRefresh(() => fetchOnce<T>(path, options, behavior), path);
}

async function fetchOnce<T>(
  path: string,
  options: RequestInit,
  behavior: PostBehavior
): Promise<T> {
  // Inclui Bearer token quando disponível — necessário para browsers que bloqueiam
  // cookies cross-origin (ex: Safari iOS com ITP ativado)
  const token = useAuthStore.getState().token;
  const authHeaders: Record<string, string> = token
    ? { Authorization: `Bearer ${token}` }
    : {};

  const res = await fetch(`${API_URL}${path}`, {
    ...options,
    credentials: "include",
    headers: {
      "Content-Type": "application/json",
      ...authHeaders,
      ...options.headers,
    },
  });

  const body = await parseResponseBody(res);

  // O JWT responde 401 sem corpo; senha incorreta volta com a mensagem da API
  const isRejectedPassword = behavior.keepSessionOnUnauthorized && body !== null;

  if (res.status === 401 && !isRejectedPassword) {
    throw new SessionUnauthorizedError();
  }

  if (!res.ok) {
    reportEmailConfirmationRequired(res.status, body);
    const fallback =
      res.status === 404
        ? "Recurso não encontrado. Verifique a configuração do servidor."
        : res.status >= 500
          ? "Erro interno do servidor. Tente novamente em instantes."
          : `HTTP ${res.status}`;
    throw createApiClientError(res.status, body, fallback);
  }

  return body as T;
}

/**
 * URL e cabeçalhos de autenticação para chamadas que não cabem no apiClient, como o streaming
 * SSE do assistente (a resposta é lida aos poucos, não como JSON único).
 */
export function buildAuthenticatedRequest(path: string): {
  url: string;
  headers: Record<string, string>;
} {
  const token = useAuthStore.getState().token;
  return {
    url: `${API_URL}${path}`,
    headers: token ? { Authorization: `Bearer ${token}` } : {},
  };
}

/** Encerra a sessão expirada (401) da mesma forma que o apiClient. */
export function expireSession(): never {
  useAuthStore.getState().logout();
  if (typeof window !== "undefined") {
    window.location.href = "/login";
  }
  throw createApiClientError(401, "Sessao expirada. Faca login novamente.");
}

export const apiClient = {
  get: <T>(path: string) => fetchWithAuth<T>(path),

  post: <T>(path: string, body?: unknown, behavior?: PostBehavior) =>
    fetchWithAuth<T>(
      path,
      {
        method: "POST",
        body: body ? JSON.stringify(body) : undefined,
      },
      behavior
    ),

  postForm: <T>(path: string, formData: FormData) =>
    sendWithSessionRefresh(() => fetch(`${API_URL}${path}`, {
      method: "POST",
      credentials: "include",
      body: formData,
    }).then(async (res) => {
      if (res.status === 401) throw new SessionUnauthorizedError();

      const body = await parseResponseBody(res);

      if (!res.ok) {
        reportEmailConfirmationRequired(res.status, body);
        throw createApiClientError(res.status, body, `HTTP ${res.status}`);
      }

      return body as T;
    }), path),

  put: <T>(path: string, body?: unknown) =>
    fetchWithAuth<T>(path, {
      method: "PUT",
      body: body ? JSON.stringify(body) : undefined,
    }),

  patch: <T>(path: string, body?: unknown) =>
    fetchWithAuth<T>(path, {
      method: "PATCH",
      body: body ? JSON.stringify(body) : undefined,
    }),

  delete: <T>(path: string) =>
    fetchWithAuth<T>(path, { method: "DELETE" }),
};
