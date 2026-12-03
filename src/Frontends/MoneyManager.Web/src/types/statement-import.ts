// Espelho dos DTOs da importação de extrato de conta bancária
// (AccountStatementImportResponseDto e afins). Enums chegam como texto em PascalCase.

export type StatementImportStatus =
  | "Queued"
  | "Processing"
  | "AwaitingReview"
  | "Failed"
  | "Confirming"
  | "Confirmed"
  | "Discarded";

export type StatementImportSourceType = "Ofx" | "Pdf" | "Images" | "Spreadsheet";

/** Situação do lançamento na comparação com as transações já cadastradas na conta. */
export type StatementImportMatchStatus =
  | "New"
  | "PossibleDuplicate"
  | "AlreadyRegistered"
  | "AlreadyImported";

/** Direção do lançamento: Income = crédito (entrada), Expense = débito (saída). */
export type StatementImportItemType = "Income" | "Expense";

export type StatementImportWarningCode =
  // Alertas de item
  | "MissingDate"
  | "MissingDescription"
  | "InvalidAmount"
  | "FutureDate"
  | "OutOfAllowedPeriod"
  | "PossibleDuplicate"
  | "AlreadyRegistered"
  | "AlreadyImported"
  | "NotFoundInSpreadsheet"
  | "LowConfidence"
  // Alertas gerais da importação
  | "BalanceMismatch"
  | "PeriodAlreadyImported"
  | "UnreadableContent"
  | "CellTruncated";

/** Conta que pode receber extrato; a sincronizada pelo Open Finance vem com o motivo do bloqueio. */
export interface StatementImportAccountResponseDto {
  id: string;
  name: string;
  /** Checking, Savings ou Investment. */
  type: string;
  color: string;
  balance: number;
  isSyncedByOpenFinance: boolean;
  blockedReason: string | null;
}

export interface StatementImportDocumentInfoResponseDto {
  bankName: string | null;
  agency: string | null;
  accountNumber: string | null;
  periodStart: string | null;
  periodEnd: string | null;
  openingBalance: number | null;
  closingBalance: number | null;
  closingBalanceDate: string | null;
}

export interface StatementImportWarningResponseDto {
  code: StatementImportWarningCode;
  message: string;
  isBlocking: boolean;
}

export interface StatementImportItemWarningResponseDto {
  code: StatementImportWarningCode;
  isBlocking: boolean;
}

export interface StatementImportSourceResponseDto {
  fileIndex: number | null;
  page: number | null;
  sheet: string | null;
  row: number | null;
}

/** Transação já cadastrada na conta que corresponde ao lançamento do extrato. */
export interface StatementImportMatchedTransactionResponseDto {
  transactionId: string;
  date: string;
  description: string;
  amount: number;
  type: string;
}

export interface StatementImportItemResponseDto {
  id: string;
  date: string | null;
  description: string;
  /** Sempre positivo; a direção vem em `type`. */
  amount: number;
  type: StatementImportItemType;
  source: StatementImportSourceResponseDto | null;
  categoryHint: string | null;
  categoryId: string | null;
  confidence: number | null;
  warnings: StatementImportItemWarningResponseDto[];
  matchStatus: StatementImportMatchStatus;
  matchedTransaction: StatementImportMatchedTransactionResponseDto | null;
  isSelectedByDefault: boolean;
  /** Já está na conta (já cadastrado ou já importado): somente leitura, nunca é cadastrado. */
  isReadOnly: boolean;
}

export interface StatementImportConfirmationResultResponseDto {
  createdCount: number;
  skippedCount: number;
  /** Efeito líquido no saldo da conta (créditos − débitos criados). */
  netAmount: number;
}

export interface AccountStatementImportResponseDto {
  id: string;
  accountId: string;
  status: StatementImportStatus;
  sourceType: StatementImportSourceType;
  fileCount: number;
  errorMessage: string | null;
  statement: StatementImportDocumentInfoResponseDto | null;
  /**
   * Saldo da conta na data do saldo final do extrato. Só na consulta individual de uma importação
   * em revisão com saldo final lido; senão null.
   */
  accountBalanceAtStatementDate: number | null;
  warnings: StatementImportWarningResponseDto[];
  items: StatementImportItemResponseDto[];
  result: StatementImportConfirmationResultResponseDto | null;
  createdAt: string;
  updatedAt: string;
  processedAt: string | null;
  confirmedAt: string | null;
  version: number;
}

export interface ConfirmStatementImportItemRequest {
  id: string;
  date: string | null;
  description: string;
  /** Valor positivo; a direção vem em `type`. */
  amount: number;
  type: StatementImportItemType;
  categoryId: string | null;
}

export interface ConfirmStatementImportRequest {
  items: ConfirmStatementImportItemRequest[];
}
