import { useAuthStore } from "@/stores/auth-store";

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "";

/** Resposta de POST /api/auth/refresh: o usuário e o novo access token (também gravado em cookie). */
export interface RefreshedSession {
  id: string;
  name: string;
  email: string;
  token: string | null;
}

// Uma única renovação em andamento por aba: os 401 simultâneos esperam a mesma chamada
let refreshInFlight: Promise<RefreshedSession | null> | null = null;

function isRefreshedSession(value: unknown): value is RefreshedSession {
  if (!value || typeof value !== "object") return false;
  const candidate = value as Record<string, unknown>;
  return (
    typeof candidate.id === "string" &&
    typeof candidate.name === "string" &&
    typeof candidate.email === "string"
  );
}

async function postRefresh(): Promise<RefreshedSession | null> {
  try {
    // fetch direto (não o apiClient): uma falha aqui não pode disparar outra renovação
    const response = await fetch(`${API_URL}/api/auth/refresh`, {
      method: "POST",
      credentials: "include",
    });
    if (!response.ok) return null;

    const body: unknown = await response.json().catch(() => null);
    if (!isRefreshedSession(body)) return null;
    return { ...body, token: typeof body.token === "string" ? body.token : null };
  } catch {
    return null;
  }
}

/**
 * Renova a sessão pelo cookie de renovação (httpOnly), sem mexer no estado. Devolve null se a API
 * recusar (cookie ausente, vencido ou revogado no logout) ou se a rede falhar.
 */
export function requestSessionRefresh(): Promise<RefreshedSession | null> {
  refreshInFlight ??= postRefresh().finally(() => {
    refreshInFlight = null;
  });
  return refreshInFlight;
}

/** Renova a sessão e grava o novo token no sessionStorage e no auth-store. */
export async function refreshSession(): Promise<boolean> {
  const session = await requestSessionRefresh();
  if (!session) return false;
  useAuthStore.getState().setSessionToken(session.token);
  return true;
}
