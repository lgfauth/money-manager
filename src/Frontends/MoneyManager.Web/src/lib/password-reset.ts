import { ApiClientError, getApiErrorCode } from "@/lib/api-errors";

/** Parâmetro da página de login que mostra o aviso de senha redefinida. */
export const PASSWORD_RESET_SUCCESS_PARAM = "senha-redefinida";

/** Mensagem do pedido de recuperação, igual à da API, para quando a resposta vier sem texto. */
export const FORGOT_PASSWORD_FALLBACK_MESSAGE =
  "Se houver uma conta com esse e-mail, enviamos um link para criar uma nova senha. Confira também a caixa de spam.";

/** O limitador `auth` da API responde 429 sem corpo. */
export const AUTH_RATE_LIMIT_MESSAGE = "Muitas tentativas seguidas. Aguarde um minuto e tente novamente.";

export function isRateLimitError(error: unknown): boolean {
  return error instanceof ApiClientError && error.statusCode === 429;
}

export interface ResetPasswordLinkErrorContent {
  title: string;
  description: string;
}

// Mensagens por código de erro da API (`UserTokenException`)
const RESET_PASSWORD_LINK_ERRORS: Record<string, ResetPasswordLinkErrorContent> = {
  token_expired: {
    title: "Este link expirou",
    description: "Os links para criar uma nova senha valem por 1 hora. Peça um novo para continuar.",
  },
  token_used: {
    title: "Este link já foi usado",
    description:
      "A senha já foi trocada com este link. Se não foi você ou se precisa trocar de novo, peça um novo link.",
  },
  token_invalid: {
    title: "Link inválido",
    description:
      "O link está incompleto ou foi substituído por um mais recente. Use o último e-mail que enviamos ou peça um novo link.",
  },
  token_email_mismatch: {
    title: "Este link é de outro endereço",
    description:
      "Ele foi enviado para um e-mail que não é mais o da conta. Peça um novo link informando o e-mail atual.",
  },
};

/**
 * Conteúdo da página de nova senha quando o link não serve mais (vencido, usado, inválido ou de
 * outro endereço); `null` para os demais erros, que o formulário mostra para tentar de novo.
 */
export function getResetPasswordLinkError(error: unknown): ResetPasswordLinkErrorContent | null {
  const code = getApiErrorCode(error);
  return (code && RESET_PASSWORD_LINK_ERRORS[code]) || null;
}

/** Link sem token no endereço: chegou incompleto. */
export const MISSING_TOKEN_LINK_ERROR = RESET_PASSWORD_LINK_ERRORS.token_invalid;
