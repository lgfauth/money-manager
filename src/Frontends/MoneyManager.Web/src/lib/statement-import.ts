import { brazilToday } from "@/lib/invoice-import-review";
import { classifyInvoiceImportFile } from "@/lib/invoice-import";
import type {
  AccountStatementImportResponseDto,
  ConfirmStatementImportItemRequest,
  StatementImportItemResponseDto,
  StatementImportItemType,
  StatementImportMatchStatus,
  StatementImportSourceType,
  StatementImportStatus,
  StatementImportWarningCode,
} from "@/types/statement-import";

// Textos, limites e regras de exibição da importação de extrato de conta, centralizados para não
// divergirem entre telas. As regras de negócio continuam no backend (CreateStatementImportValidator,
// StatementImportReviewService e AccountStatementImportService): aqui só orientamos o usuário, e a
// confirmação é sempre revalidada pelo servidor.

export { brazilToday };

// ── Rotas ────────────────────────────────────────────────────────────────────────────────────

/** Lista das importações de extrato. */
export const STATEMENT_IMPORTS_HREF = "/accounts/statement-imports";

/** Tela de uma importação (acompanhamento, revisão e resultado). */
export const statementImportHref = (importId: string) =>
  `${STATEMENT_IMPORTS_HREF}/${importId}`;

/** Tela de envio, com a conta pré-selecionada quando informada. */
export const newStatementImportHref = (accountId?: string) =>
  accountId
    ? `${STATEMENT_IMPORTS_HREF}/new?accountId=${encodeURIComponent(accountId)}`
    : `${STATEMENT_IMPORTS_HREF}/new`;

/** Transações da conta, para conferir o que foi importado. */
export const accountTransactionsHref = (accountId: string) =>
  `/transactions?accountId=${encodeURIComponent(accountId)}`;

// ── Estados ──────────────────────────────────────────────────────────────────────────────────

/** Estados em que o job ainda muda sozinho e a tela deve consultar a API periodicamente. */
export const ACTIVE_STATEMENT_IMPORT_STATUSES: readonly StatementImportStatus[] = [
  "Queued",
  "Processing",
  "Confirming",
];

export const isActiveStatementImport = (status: StatementImportStatus | undefined) =>
  !!status && ACTIVE_STATEMENT_IMPORT_STATUSES.includes(status);

/** Intervalo de consulta da tela da importação enquanto o job está ativo. */
export const STATEMENT_IMPORT_DETAIL_POLL_MS = 5_000;

/** Intervalo de consulta da lista (indicador do header e avisos) enquanto houver job ativo. */
export const STATEMENT_IMPORT_LIST_POLL_MS = 10_000;

/** Importações que o indicador do header mostra: em andamento ou aguardando a revisão. */
export const needsStatementImportAttention = (status: StatementImportStatus) =>
  isActiveStatementImport(status) || status === "AwaitingReview";

/** Estados de leitura do extrato (PDF, imagens e planilha), antes da revisão. */
export const isReadingStatementImport = (status: StatementImportStatus | undefined) =>
  status === "Queued" || status === "Processing";

/** Tempo na fila a partir do qual a tela orienta o usuário (sem prometer prazo). */
export const STATEMENT_IMPORT_LONG_QUEUE_MS = 10 * 60 * 1000;

export const statementImportStatusLabels: Record<StatementImportStatus, string> = {
  Queued: "Na fila",
  Processing: "Lendo o extrato",
  AwaitingReview: "Aguardando revisão",
  Failed: "Falhou",
  Confirming: "Cadastrando",
  Confirmed: "Importado",
  Discarded: "Descartado",
};

export function describeStatementImportFiles(
  sourceType: StatementImportSourceType,
  fileCount: number
): string {
  switch (sourceType) {
    case "Ofx":
      return "1 arquivo OFX";
    case "Pdf":
      return "1 arquivo PDF";
    case "Spreadsheet":
      return "1 planilha .xlsx";
    case "Images":
      return fileCount === 1 ? "1 imagem" : `${fileCount} imagens`;
  }
}

export const statementAccountTypeLabels: Record<string, string> = {
  Checking: "Conta corrente",
  Savings: "Poupança",
  Investment: "Investimento",
};

/** Tipos de conta que aceitam extrato (contas `Cash` não mostram a opção). */
export const STATEMENT_IMPORT_ACCOUNT_TYPES: readonly string[] = ["Checking", "Savings", "Investment"];

export const supportsStatementImport = (accountType: string) =>
  STATEMENT_IMPORT_ACCOUNT_TYPES.includes(accountType);

// ── Envio ────────────────────────────────────────────────────────────────────────────────────
// Espelho de CreateStatementImportValidator: um OFX, um PDF, 1 a 10 imagens ou uma planilha .xlsx,
// sem misturar tipos. O servidor também reconhece o OFX pelo conteúdo; no navegador, o critério é a
// extensão .ofx, e os demais tipos seguem a mesma classificação da importação de fatura.

const MB = 1024 * 1024;

export const STATEMENT_IMPORT_UPLOAD_LIMITS = {
  maxOfxBytes: 5 * MB,
  maxPdfBytes: 20 * MB,
  maxImages: 10,
  maxImageBytes: 10 * MB,
  maxTotalImageBytes: 40 * MB,
  maxSpreadsheetBytes: 5 * MB,
} as const;

export const STATEMENT_IMPORT_UPLOAD_MESSAGES = {
  noFiles: "Envie o extrato da conta em OFX, PDF, imagens ou planilha .xlsx.",
  emptyFile: "O arquivo enviado está vazio.",
  unsupportedType:
    "Formato de arquivo não aceito. Envie o extrato em OFX (o formato mais preciso), PDF, imagens JPEG, PNG ou WebP, ou planilha .xlsx. Arquivos .xls, .xlsm, .csv e .qif não são aceitos: exporte o extrato em um desses formatos pelo site ou aplicativo do banco.",
  heic:
    "Fotos em HEIC (padrão do iPhone) não são aceitas. Tire um print da tela, ou em Ajustes › Câmera › Formatos escolha \"Mais compatível\" para salvar as fotos em JPEG.",
  mixedTypes:
    "Envie um único OFX, um único PDF, uma única planilha ou só imagens, sem misturar os tipos de arquivo.",
  singleOfx: "Envie apenas um arquivo OFX por importação.",
  ofxTooLarge: "O arquivo OFX excede o tamanho máximo de 5 MB.",
  singlePdf: "Envie apenas um PDF por importação.",
  pdfTooLarge: "O PDF excede o tamanho máximo de 20 MB.",
  tooManyImages: "Envie no máximo 10 imagens por importação.",
  imageTooLarge: "Cada imagem pode ter no máximo 10 MB.",
  imagesTooLarge: "As imagens somam mais de 40 MB.",
  singleSpreadsheet: "Envie apenas uma planilha por importação.",
  spreadsheetTooLarge: "A planilha excede o tamanho máximo de 5 MB.",
} as const;

/** Valor do atributo `accept` do seletor de arquivos (inclui .xlsx enviado como octet-stream). */
export const STATEMENT_IMPORT_ACCEPT =
  ".ofx,application/x-ofx,application/ofx," +
  "application/pdf,.pdf,image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp," +
  "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet,.xlsx";

/** Tipos aceitos pela câmera do celular. */
export const STATEMENT_IMPORT_CAMERA_ACCEPT = "image/jpeg,image/png,image/webp";

export const isOfxFile = (file: File) => file.name.toLowerCase().endsWith(".ofx");

type StatementUploadFileKind = StatementImportSourceType | "Legacy" | "Heic" | "Unsupported";

/** Classifica o arquivo como o servidor faria: OFX pela extensão; os demais pelo tipo declarado. */
export function classifyStatementImportFile(file: File): StatementUploadFileKind {
  if (isOfxFile(file)) return "Ofx";
  return classifyInvoiceImportFile(file);
}

/** Tipo de origem do lote, quando todos os arquivos são do mesmo tipo aceito. */
export function resolveStatementImportSourceType(files: File[]): StatementImportSourceType | null {
  const kinds = new Set(files.map(classifyStatementImportFile));
  if (kinds.size !== 1) return null;
  const [kind] = kinds;
  return kind === "Ofx" || kind === "Pdf" || kind === "Images" || kind === "Spreadsheet"
    ? kind
    : null;
}

/** Primeira regra de envio violada, com a mesma mensagem do servidor, ou `null` se pode enviar. */
export function validateStatementImportFiles(files: File[]): string | null {
  const m = STATEMENT_IMPORT_UPLOAD_MESSAGES;
  const limits = STATEMENT_IMPORT_UPLOAD_LIMITS;

  if (files.length === 0) return m.noFiles;
  if (files.some((f) => f.size <= 0)) return m.emptyFile;

  const kinds = files.map(classifyStatementImportFile);
  if (kinds.includes("Heic")) return m.heic;
  if (kinds.includes("Legacy") || kinds.includes("Unsupported")) return m.unsupportedType;

  const sourceType = resolveStatementImportSourceType(files);
  if (!sourceType) return m.mixedTypes;

  switch (sourceType) {
    case "Ofx":
      if (files.length > 1) return m.singleOfx;
      if (files[0].size > limits.maxOfxBytes) return m.ofxTooLarge;
      return null;
    case "Pdf":
      if (files.length > 1) return m.singlePdf;
      if (files[0].size > limits.maxPdfBytes) return m.pdfTooLarge;
      return null;
    case "Images":
      if (files.length > limits.maxImages) return m.tooManyImages;
      if (files.some((f) => f.size > limits.maxImageBytes)) return m.imageTooLarge;
      if (files.reduce((sum, f) => sum + f.size, 0) > limits.maxTotalImageBytes)
        return m.imagesTooLarge;
      return null;
    case "Spreadsheet":
      if (files.length > 1) return m.singleSpreadsheet;
      if (files[0].size > limits.maxSpreadsheetBytes) return m.spreadsheetTooLarge;
      return null;
  }
}

/** Mensagem de erro do envio por status HTTP, quando a API não traz uma própria. */
export const STATEMENT_IMPORT_UPLOAD_ERROR_FALLBACKS: Record<number, string> = {
  400: "Os arquivos do extrato foram recusados. Confira o formato e tente de novo.",
  404: "Conta não encontrada. Escolha outra conta.",
  409: "Não foi possível enviar o extrato desta conta agora.",
  413: "Os arquivos são grandes demais para envio. Envie no máximo 5 MB (OFX ou planilha), 20 MB (PDF) ou 40 MB (imagens).",
  503: "A leitura de imagens está indisponível no momento. Tente novamente em alguns minutos ou envie o extrato em OFX ou PDF.",
};

export const STATEMENT_IMPORT_UPLOAD_FALLBACK =
  "Não foi possível enviar o extrato. Tente novamente em instantes.";

export const STATEMENT_IMPORT_NETWORK_ERROR =
  "Não foi possível enviar: verifique sua conexão com a internet e tente de novo. Os arquivos continuam selecionados.";

// ── Revisão ──────────────────────────────────────────────────────────────────────────────────

/** Lançamentos com data anterior a hoje − 93 dias não podem ser importados. */
export const MAX_DAYS_IN_PAST = 93;
export const MAX_DESCRIPTION_LENGTH = 500;

/** Alertas de item que impedem a confirmação sem correção (BlockingItemCodes do backend). */
const BLOCKING_ITEM_WARNINGS: ReadonlySet<StatementImportWarningCode> = new Set([
  "MissingDate",
  "MissingDescription",
  "InvalidAmount",
  "FutureDate",
  "OutOfAllowedPeriod",
  "NotFoundInSpreadsheet",
]);

/** Alertas recalculados após a edição do usuário (RuleCodes do backend). */
const EDITABLE_ITEM_WARNINGS: ReadonlySet<StatementImportWarningCode> = new Set([
  "MissingDate",
  "MissingDescription",
  "InvalidAmount",
  "FutureDate",
  "OutOfAllowedPeriod",
]);

/** Situação na comparação com a conta: mostrada pelo grupo, não como alerta do item. */
const MATCH_WARNINGS: ReadonlySet<StatementImportWarningCode> = new Set([
  "PossibleDuplicate",
  "AlreadyRegistered",
  "AlreadyImported",
]);

export const isBlockingItemWarning = (code: StatementImportWarningCode) =>
  BLOCKING_ITEM_WARNINGS.has(code);

export const itemWarningTexts: Partial<
  Record<StatementImportWarningCode, { label: string; help: string }>
> = {
  MissingDate: { label: "Sem data", help: "Informe a data do lançamento." },
  MissingDescription: { label: "Sem descrição", help: "Informe a descrição do lançamento." },
  InvalidAmount: { label: "Valor inválido", help: "O valor deve ser maior que zero." },
  FutureDate: { label: "Data futura", help: "A data não pode ser posterior a hoje." },
  OutOfAllowedPeriod: {
    label: `Mais de ${MAX_DAYS_IN_PAST} dias`,
    help: `Lançamentos com mais de ${MAX_DAYS_IN_PAST} dias não podem ser importados. Corrija a data ou desmarque o lançamento.`,
  },
  NotFoundInSpreadsheet: {
    label: "Não encontrado na planilha",
    help: "O valor ou a data não aparecem na linha indicada da planilha. Desmarque o lançamento.",
  },
  LowConfidence: {
    label: "Leitura incerta",
    help: "A leitura deste lançamento pode ter erros. Confira data, descrição e valor.",
  },
};

/** Grupos da revisão: o que entra, o que pode ser repetido e o que já está na conta. */
export type StatementReviewGroup = "new" | "possibleDuplicate" | "registered";

export function reviewGroupOf(matchStatus: StatementImportMatchStatus): StatementReviewGroup {
  switch (matchStatus) {
    case "PossibleDuplicate":
      return "possibleDuplicate";
    case "AlreadyRegistered":
    case "AlreadyImported":
      return "registered";
    default:
      return "new";
  }
}

export const statementReviewGroupTexts: Record<
  StatementReviewGroup,
  { label: string; description: string }
> = {
  new: {
    label: "Novos",
    description: "Lançamentos que não estão na conta. Vêm marcados: desmarque o que não deve entrar.",
  },
  possibleDuplicate: {
    label: "Possíveis duplicados",
    description:
      "Há na conta uma transação de mesmo valor com data próxima ou descrição diferente. Vêm desmarcados: marque só se for outro lançamento.",
  },
  registered: {
    label: "Já cadastrados",
    description:
      "Estes lançamentos já estão na conta e não serão cadastrados de novo. Confira a transação correspondente ao lado.",
  },
};

export const matchStatusLabels: Record<StatementImportMatchStatus, string> = {
  New: "Novo",
  PossibleDuplicate: "Possível duplicado",
  AlreadyRegistered: "Já cadastrado",
  AlreadyImported: "Já importado",
};

/** Lançamento editável na revisão: valores atuais (editados ou não) e se está marcado. */
export interface StatementReviewItemState {
  selected: boolean;
  /** "yyyy-mm-dd" ou "" quando sem data. */
  date: string;
  description: string;
  /** Sempre positivo; a direção fica em `type`. */
  amount: number;
  type: StatementImportItemType;
  categoryId: string | null;
}

export interface StatementReviewState {
  items: Record<string, StatementReviewItemState>;
}

export function buildInitialStatementReviewState(
  job: AccountStatementImportResponseDto
): StatementReviewState {
  const items: Record<string, StatementReviewItemState> = {};
  for (const item of job.items) {
    items[item.id] = {
      selected: item.isSelectedByDefault && !item.isReadOnly,
      date: item.date ? item.date.slice(0, 10) : "",
      description: item.description,
      amount: Math.abs(item.amount),
      type: item.type,
      categoryId: item.categoryId,
    };
  }
  return { items };
}

/**
 * Aplica um rascunho salvo sobre os dados do servidor. Itens que não existem mais são ignorados;
 * itens sem rascunho partem do estado inicial; itens somente leitura nunca voltam marcados.
 */
export function restoreStatementReviewState(
  job: AccountStatementImportResponseDto,
  draft: StatementReviewState
): StatementReviewState {
  const initial = buildInitialStatementReviewState(job);
  const items: Record<string, StatementReviewItemState> = {};
  for (const item of job.items) {
    const saved = draft.items?.[item.id];
    items[item.id] =
      saved && !item.isReadOnly
        ? { ...initial.items[item.id], ...saved }
        : initial.items[item.id];
  }
  return { items };
}

const sameItemState = (a: StatementReviewItemState, b: StatementReviewItemState) =>
  a.selected === b.selected &&
  a.date === b.date &&
  a.description === b.description &&
  a.amount === b.amount &&
  a.type === b.type &&
  a.categoryId === b.categoryId;

export function isSameStatementReviewState(a: StatementReviewState, b: StatementReviewState): boolean {
  const ids = Object.keys(a.items);
  if (ids.length !== Object.keys(b.items).length) return false;
  return ids.every((id) => b.items[id] !== undefined && sameItemState(a.items[id], b.items[id]));
}

function addDays(isoDate: string, days: number): string {
  const [y, m, d] = isoDate.split("-").map(Number);
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10);
}

/** Regras de item que a edição pode corrigir (ValidateItem do backend). */
export function validateStatementItemLocally(
  state: StatementReviewItemState,
  today: string
): StatementImportWarningCode[] {
  const codes: StatementImportWarningCode[] = [];
  if (!state.date) codes.push("MissingDate");
  else if (state.date > today) codes.push("FutureDate");
  else if (state.date < addDays(today, -MAX_DAYS_IN_PAST)) codes.push("OutOfAllowedPeriod");
  if (!state.description.trim()) codes.push("MissingDescription");
  if (!(state.amount > 0)) codes.push("InvalidAmount");
  return codes;
}

/**
 * Alertas atuais do item: os de leitura do servidor (planilha, leitura incerta) mais os
 * recalculados a partir dos valores editados. A situação na comparação não entra: ela é o grupo.
 */
export function currentStatementItemWarnings(
  item: StatementImportItemResponseDto,
  state: StatementReviewItemState,
  today: string
): StatementImportWarningCode[] {
  const fromServer = item.warnings
    .map((w) => w.code)
    .filter((code) => !EDITABLE_ITEM_WARNINGS.has(code) && !MATCH_WARNINGS.has(code));
  return [...fromServer, ...validateStatementItemLocally(state, today)];
}

/** Efeito do lançamento no saldo: crédito soma, débito subtrai. */
export const signedStatementAmount = (state: StatementReviewItemState) =>
  state.type === "Income" ? state.amount : -state.amount;

/** "Descrição (dd/MM)" — mesmo formato que o backend usa nas mensagens de erro da confirmação. */
export function describeStatementItemForErrors(state: StatementReviewItemState): string {
  const description = state.description.trim() || "Lançamento sem descrição";
  if (!state.date) return description;
  const [, month, day] = state.date.split("-");
  return `${description} (${day}/${month})`;
}

export function toConfirmStatementItem(
  id: string,
  state: StatementReviewItemState
): ConfirmStatementImportItemRequest {
  return {
    id,
    date: state.date || null,
    description: state.description.trim(),
    amount: state.amount,
    type: state.type,
    categoryId: state.categoryId,
  };
}

/** Diferença a partir da qual dois saldos não conferem. */
export const BALANCE_TOLERANCE = 0.01;

export interface StatementBalanceComparison {
  /** Saldo final impresso no extrato. */
  statementBalance: number;
  /** Data do saldo do extrato ("yyyy-mm-dd..."), ou o fim do período. */
  balanceDate: string | null;
  /** Saldo da conta nessa data, antes da importação. */
  accountBalance: number;
  /** Saldo da conta nessa data somando os lançamentos selecionados. */
  projectedBalance: number;
  /** Extrato − conta projetada. */
  difference: number;
  matches: boolean;
}

/**
 * Comparação do saldo final do extrato com o da conta na mesma data, somando o efeito dos
 * lançamentos selecionados. Só informativa: nunca impede a importação. Null quando o extrato não
 * traz saldo final ou a API não calculou o saldo da conta.
 */
export function compareStatementBalance(
  job: AccountStatementImportResponseDto,
  selectedEffect: number
): StatementBalanceComparison | null {
  const statementBalance = job.statement?.closingBalance;
  const accountBalance = job.accountBalanceAtStatementDate;
  if (statementBalance === null || statementBalance === undefined) return null;
  if (accountBalance === null || accountBalance === undefined) return null;

  const projectedBalance = accountBalance + selectedEffect;
  const difference = statementBalance - projectedBalance;
  return {
    statementBalance,
    balanceDate: job.statement?.closingBalanceDate ?? job.statement?.periodEnd ?? null,
    accountBalance,
    projectedBalance,
    difference,
    matches: Math.abs(difference) < BALANCE_TOLERANCE,
  };
}
