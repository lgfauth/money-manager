export interface ApiError {
  message: string;
  statusCode: number;
}

export interface LoginRequestDto {
  email: string;
  password: string;
}

export interface LoginResponseDto {
  id: string;
  name: string;
  email: string;
  token?: string;
}

export interface RegisterRequestDto {
  name: string;
  email: string;
  password: string;
}

export interface DataCountDto {
  totalAccounts: number;
  totalTransactions: number;
  totalCategories: number;
  totalBudgets: number;
  totalRecurringTransactions: number;
}

export interface DeleteAccountRequestDto {
  password: string;
  confirmationText: string;
}

/** Corpo de erro da API Operacional (`ApiErrorResponse`). */
export interface ApiErrorResponseDto {
  statusCode: number;
  message: string;
  /** Código estável do motivo (ex.: `token_expired`); vazio nos erros sem motivo específico. */
  code?: string | null;
  /** Segundos até a próxima tentativa ser aceita, nos erros de limite (429). */
  retryAfterSeconds?: number | null;
}

/** Usuário da sessão, como `GET /api/auth/me` devolve. */
export interface CurrentUserDto {
  id: string;
  name: string;
  email: string;
  bankMcpKeyExpired?: boolean;
  emailConfirmed?: boolean;
  /** Prazo para confirmar o e-mail (UTC); vazio para quem se cadastrou antes da confirmação. */
  emailConfirmationDeadline?: string | null;
}

export interface ConfirmEmailRequestDto {
  token: string;
}

export type ConfirmEmailStatus = "Confirmed" | "AlreadyConfirmed";

export interface ConfirmEmailResponseDto {
  status: ConfirmEmailStatus;
}

export type ResendEmailConfirmationStatus = "Sent" | "AlreadyConfirmed";

export interface ResendEmailConfirmationResponseDto {
  status: ResendEmailConfirmationStatus;
}

export interface ForgotPasswordRequestDto {
  email: string;
}

/** Resposta do "Esqueci minha senha": sempre a mesma, exista a conta ou não. */
export interface ForgotPasswordResponseDto {
  message: string;
}

export interface ResetPasswordRequestDto {
  token: string;
  newPassword: string;
}
