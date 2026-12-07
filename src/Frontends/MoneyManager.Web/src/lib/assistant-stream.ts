import {
  buildAuthenticatedRequest,
  reportEmailConfirmationRequired,
  SessionUnauthorizedError,
  sendWithSessionRefresh,
} from "@/lib/api-client";
import { createApiClientError } from "@/lib/api-errors";
import type { AssistantStreamEvent } from "@/types/assistant";

const KNOWN_EVENTS = new Set(["tool_start", "tool_end", "pending_action", "text_delta", "done", "error"]);

/**
 * Interpreta um bloco SSE ("event: nome\ndata: json"). Linhas "data:" repetidas são unidas
 * com quebra de linha, como manda o formato. Eventos desconhecidos são ignorados.
 */
export function parseSseBlock(block: string): AssistantStreamEvent | null {
  let event = "message";
  const data: string[] = [];

  for (const rawLine of block.split("\n")) {
    const line = rawLine.endsWith("\r") ? rawLine.slice(0, -1) : rawLine;
    if (line.startsWith(":") || line.length === 0) continue;
    const separator = line.indexOf(":");
    const field = separator === -1 ? line : line.slice(0, separator);
    let value = separator === -1 ? "" : line.slice(separator + 1);
    if (value.startsWith(" ")) value = value.slice(1);

    if (field === "event") event = value;
    else if (field === "data") data.push(value);
  }

  if (!KNOWN_EVENTS.has(event) || data.length === 0) return null;
  return { event, data: JSON.parse(data.join("\n")) } as AssistantStreamEvent;
}

interface StreamQuestionOptions {
  question: string;
  /** Sem id, a API cria uma conversa nova. */
  conversationId?: string | null;
  signal?: AbortSignal;
  onEvent: (event: AssistantStreamEvent) => void;
}

/**
 * Envia a pergunta ao assistente e lê a resposta em streaming (SSE), chamando onEvent a cada
 * evento. Recusas antes do stream abrir (premium, cota, consentimento, indisponível, validação)
 * chegam com status HTTP e viram ApiClientError, como no apiClient.
 */
export async function streamAssistantQuestion({
  question,
  conversationId,
  signal,
  onEvent,
}: StreamQuestionOptions): Promise<void> {
  const path = conversationId
    ? `/api/assistant/conversations/${encodeURIComponent(conversationId)}/messages`
    : "/api/assistant/conversations/messages";
  // O 401 chega antes de o streaming começar: só nesse caso a pergunta é repetida, após renovar a
  // sessão (o token é lido de novo a cada envio)
  const response = await sendWithSessionRefresh(async () => {
    const { url, headers } = buildAuthenticatedRequest(path);
    const sent = await fetch(url, {
      method: "POST",
      credentials: "include",
      headers: {
        "Content-Type": "application/json",
        Accept: "text/event-stream",
        ...headers,
      },
      body: JSON.stringify({ question }),
      signal,
    });
    if (sent.status === 401) throw new SessionUnauthorizedError();
    return sent;
  }, path);

  if (!response.ok || !response.body) {
    const text = await response.text().catch(() => "");
    let body: unknown = text || null;
    try {
      body = text ? JSON.parse(text) : null;
    } catch {
      // Corpo sem JSON (proxy): fica o texto
    }
    reportEmailConfirmationRequired(response.status, body);
    throw createApiClientError(
      response.status,
      body,
      response.status >= 500
        ? "O assistente está indisponível no momento. Tente novamente mais tarde."
        : `HTTP ${response.status}`
    );
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = "";

  while (true) {
    const { value, done } = await reader.read();
    buffer += decoder.decode(value, { stream: !done });
    buffer = buffer.replace(/\r\n/g, "\n");

    let boundary = buffer.indexOf("\n\n");
    while (boundary !== -1) {
      const parsed = parseSseBlock(buffer.slice(0, boundary));
      buffer = buffer.slice(boundary + 2);
      if (parsed) onEvent(parsed);
      boundary = buffer.indexOf("\n\n");
    }

    if (done) break;
  }

  // Último evento sem a linha em branco final
  if (buffer.trim().length > 0) {
    const parsed = parseSseBlock(buffer);
    if (parsed) onEvent(parsed);
  }
}
