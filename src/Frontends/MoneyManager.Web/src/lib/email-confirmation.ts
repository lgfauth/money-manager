const DAY_MS = 24 * 60 * 60 * 1000;

/** Código do 403 da API para quem passou do prazo sem confirmar o e-mail (com o bloqueio ligado). */
export const EMAIL_NOT_CONFIRMED_CODE = "email_not_confirmed";

/** Resposta de bloqueio por e-mail não confirmado, a partir do status e do corpo já lido. */
export function isEmailNotConfirmedResponse(status: number, body: unknown): boolean {
  if (status !== 403 || !body || typeof body !== "object") return false;
  return (body as { code?: unknown }).code === EMAIL_NOT_CONFIRMED_CODE;
}

/**
 * Dias que faltam até o prazo de confirmação, arredondados para cima (faltando 3 horas, "1 dia").
 * `null` quando não há prazo (usuários cadastrados antes da confirmação de e-mail) ou a data é
 * inválida; 0 quando o prazo já passou.
 */
export function getDaysUntilDeadline(
  deadline: string | null | undefined,
  now: number = Date.now()
): number | null {
  if (!deadline) return null;

  const deadlineMs = new Date(deadline).getTime();
  if (Number.isNaN(deadlineMs)) return null;

  return Math.max(0, Math.ceil((deadlineMs - now) / DAY_MS));
}

/** Texto do prazo no aviso de confirmação. */
export function describeConfirmationDeadline(daysLeft: number | null): string | null {
  if (daysLeft === null) return null;
  if (daysLeft === 0) return "O prazo para confirmar terminou. Confirme o quanto antes.";
  return daysLeft === 1 ? "Falta 1 dia para confirmar." : `Faltam ${daysLeft} dias para confirmar.`;
}

export interface ConfirmEmailErrorContent {
  title: string;
  description: string;
}

// Mensagens por código de erro da API (`UserTokenException`)
const CONFIRM_EMAIL_ERRORS: Record<string, ConfirmEmailErrorContent> = {
  token_expired: {
    title: "Este link expirou",
    description: "Os links de confirmação valem por 7 dias. Peça um novo para confirmar seu e-mail.",
  },
  token_used: {
    title: "Este link já foi usado",
    description: "Se o seu e-mail ainda aparece como não confirmado, peça um novo link.",
  },
  token_invalid: {
    title: "Link inválido",
    description:
      "O link está incompleto ou foi substituído por um mais recente. Use o último e-mail que enviamos ou peça um novo link.",
  },
  token_email_mismatch: {
    title: "Este link é de outro endereço",
    description:
      "Ele foi enviado para um e-mail que não é mais o da conta. Confirme pelo link enviado ao endereço atual ou peça um novo.",
  },
};

const GENERIC_CONFIRM_EMAIL_ERROR: ConfirmEmailErrorContent = {
  title: "Não foi possível confirmar agora",
  description: "Verifique sua conexão e tente novamente em instantes.",
};

/** Título e texto da página de confirmação para o código de erro devolvido pela API. */
export function getConfirmEmailErrorContent(code: string | null): ConfirmEmailErrorContent {
  return (code && CONFIRM_EMAIL_ERRORS[code]) || GENERIC_CONFIRM_EMAIL_ERROR;
}

/** Erros definitivos do link: repetir a mesma chamada não muda o resultado. */
export function isConfirmEmailLinkError(code: string | null): boolean {
  return !!code && code in CONFIRM_EMAIL_ERRORS;
}
