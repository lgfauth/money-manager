import type {
  AssistantChatMessage,
  AssistantColumnKind,
  AssistantConversationMessageDto,
  AssistantDisplaySourceDto,
  AssistantFeedbackReason,
  AssistantPendingActionDto,
  AssistantPendingActionItemDto,
} from "@/types/assistant";

const MONTHS = [
  "janeiro", "fevereiro", "março", "abril", "maio", "junho",
  "julho", "agosto", "setembro", "outubro", "novembro", "dezembro",
];

interface CalendarDate {
  year: number;
  month: number;
  day: number;
}

/** Lê "AAAA-MM-DD" (ou o início de um ISO) sem conversão de fuso. */
function parseCalendarDate(value: string | null | undefined): CalendarDate | null {
  const match = value?.match(/^(\d{4})-(\d{2})-(\d{2})/);
  if (!match) return null;
  return { year: Number(match[1]), month: Number(match[2]), day: Number(match[3]) };
}

function pad(value: number) {
  return String(value).padStart(2, "0");
}

function toIsoDate(date: CalendarDate) {
  return `${date.year}-${pad(date.month)}-${pad(date.day)}`;
}

function toBrazilianDate(date: CalendarDate) {
  return `${pad(date.day)}/${pad(date.month)}/${date.year}`;
}

function daysInMonth(year: number, month: number) {
  return new Date(year, month, 0).getDate();
}

/** "outubro de 2026" para um mês inteiro, senão "01/10/2026 a 15/10/2026" (mesmo critério da API). */
export function formatPeriodLabel(startValue: string | null, endValue: string | null): string | null {
  const start = parseCalendarDate(startValue);
  const end = parseCalendarDate(endValue);
  if (!start || !end) return null;

  const isWholeMonth =
    start.day === 1 &&
    start.year === end.year &&
    start.month === end.month &&
    end.day === daysInMonth(end.year, end.month);

  if (isWholeMonth) return `${MONTHS[start.month - 1]} de ${start.year}`;
  if (toIsoDate(start) === toIsoDate(end)) return toBrazilianDate(start);
  return `${toBrazilianDate(start)} a ${toBrazilianDate(end)}`;
}

/** "Baseado em 12 transações de outubro de 2026". */
export function formatSourceLabel(source: AssistantDisplaySourceDto): string {
  const count = `${source.itemCount} ${source.itemCount === 1 ? "transação" : "transações"}`;
  const period = formatPeriodLabel(source.startDate, source.endDate);
  return period ? `Baseado em ${count} de ${period}` : `Baseado em ${count}`;
}

/**
 * Link para /transactions com os filtros que a página lê da URL. Sem link quando o filtro
 * principal foi texto livre (a página não filtra por texto pela URL) ou quando não há filtro.
 */
export function buildSourceHref(source: AssistantDisplaySourceDto): string | null {
  if (source.hasTextFilter) return null;

  const params = new URLSearchParams();
  const start = parseCalendarDate(source.startDate);
  const end = parseCalendarDate(source.endDate);
  if (start) params.set("startDate", toIsoDate(start));
  if (end) params.set("endDate", toIsoDate(end));
  if (source.categoryId) params.set("categoryId", source.categoryId);
  if (source.accountId) params.set("accountId", source.accountId);
  if (source.transactionType) params.set("type", source.transactionType);
  if (source.tab) params.set("tab", source.tab);

  const query = params.toString();
  return query ? `/transactions?${query}` : null;
}

const numberFormatter = new Intl.NumberFormat("pt-BR", { maximumFractionDigits: 2 });

/**
 * Valor de uma célula da tabela. Dinheiro passa por formatMoney, que aplica o modo de ocultar
 * valores; datas viram dd/mm/aaaa; números usam o formato brasileiro.
 */
export function formatCellValue(
  value: string | null | undefined,
  kind: AssistantColumnKind,
  formatMoney: (amount: number, currency?: string) => string,
  currency?: string | null
): string {
  if (value === null || value === undefined || value === "") return "—";

  switch (kind) {
    case "money": {
      const amount = Number(value);
      return Number.isFinite(amount) ? formatMoney(amount, currency || "BRL") : value;
    }
    case "date": {
      const date = parseCalendarDate(value);
      return date ? toBrazilianDate(date) : value;
    }
    case "number": {
      const amount = Number(value);
      return Number.isFinite(amount) ? numberFormatter.format(amount) : value;
    }
    default:
      return value;
  }
}

/** "00h00 de 02/12" no horário de Brasília. */
export function formatQuotaReset(resetsAt: string): string {
  const date = new Date(resetsAt);
  if (Number.isNaN(date.getTime())) return "meia-noite";

  const parts = new Intl.DateTimeFormat("pt-BR", {
    timeZone: "America/Sao_Paulo",
    day: "2-digit",
    month: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  }).formatToParts(date);
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find((p) => p.type === type)?.value ?? "";
  return `${part("hour")}h${part("minute")} de ${part("day")}/${part("month")}`;
}

/** Motivos rápidos do 👎, na ordem exibida. */
export const ASSISTANT_FEEDBACK_REASONS: { value: AssistantFeedbackReason; label: string }[] = [
  { value: "wrong", label: "Resposta errada" },
  { value: "misunderstood", label: "Não entendeu a pergunta" },
  { value: "slow", label: "Demorou demais" },
  { value: "other", label: "Outro motivo" },
];

/**
 * Converte o histórico da API nas mensagens do painel, para a conversa reaberta aparecer como na
 * primeira exibição: texto, tabelas, fontes e cartões de confirmação (com a situação atual). Resposta com erro ou tempo esgotado tem gravada só a
 * mensagem amigável, que aparece como erro. Os rótulos das ferramentas não são gravados.
 */
export function toChatMessages(messages: AssistantConversationMessageDto[]): AssistantChatMessage[] {
  return messages.map((message) => {
    if (message.role === "User") {
      return {
        id: message.id,
        role: "user",
        text: message.content,
        status: "ok",
        tools: [],
        displayBlocks: [],
        actions: [],
      };
    }

    const isError = message.status === "Error" || message.status === "Timeout";
    return {
      id: message.id,
      role: "assistant",
      text: isError ? "" : message.content,
      status: isError ? "error" : message.status === "Refused" ? "refused" : "ok",
      tools: [],
      displayBlocks: message.displayBlocks ?? [],
      actions: (message.pendingActions ?? []).map(normalizeAction),
      errorMessage: isError ? message.content : undefined,
      messageId: message.id,
      feedback: message.feedback,
    };
  });
}

/** Situação exibida no cartão: pendente com o prazo vencido aparece como expirada. */
export function getEffectiveActionStatus(
  action: Pick<AssistantPendingActionDto, "status" | "expiresAt">,
  now: number = Date.now()
): AssistantPendingActionDto["status"] {
  if (action.status !== "Pending") return action.status;
  const expiresAt = Date.parse(action.expiresAt);
  return Number.isFinite(expiresAt) && now >= expiresAt ? "Expired" : "Pending";
}

/** Garante a lista de itens mesmo numa resposta sem o campo (proposta individual antiga). */
export function normalizeAction<T extends AssistantPendingActionDto>(action: T): T {
  return Array.isArray(action.items) ? action : { ...action, items: [] };
}

/** "14:32" no horário de Brasília; vazio para data inválida. */
export function formatTimeInBrazil(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  return new Intl.DateTimeFormat("pt-BR", {
    timeZone: "America/Sao_Paulo",
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  }).format(date);
}

/** "9 alteradas, 1 não alterada, 2 não selecionadas": resultado de um lote confirmado. */
export function formatBatchSummary(items: Pick<AssistantPendingActionItemDto, "status">[]): string {
  const count = (status: AssistantPendingActionItemDto["status"]) => items.filter((item) => item.status === status).length;
  const parts = [
    [count("Applied"), "alterada", "alteradas"],
    [count("Failed"), "não alterada", "não alteradas"],
    [count("NotSelected"), "não selecionada", "não selecionadas"],
    [count("Pending"), "não confirmada", "não confirmadas"],
  ] as const;
  return parts
    .filter(([total]) => total > 0)
    .map(([total, singular, plural]) => `${total} ${total === 1 ? singular : plural}`)
    .join(", ");
}

/** "28/10/2026" a partir de "AAAA-MM-DD..." sem conversão de fuso. */
export function formatCalendarDate(value: string): string {
  const date = parseCalendarDate(value);
  return date ? toBrazilianDate(date) : value;
}

/** "Hoje, 14:32", "Ontem, 09:05" ou "28/11/2026", no fuso do navegador. */
export function formatConversationDate(value: string, now: Date = new Date()): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";

  const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  const days = Math.round((startOfDay(now) - startOfDay(date)) / 86_400_000);
  const time = `${pad(date.getHours())}:${pad(date.getMinutes())}`;

  if (days === 0) return `Hoje, ${time}`;
  if (days === 1) return `Ontem, ${time}`;
  return `${pad(date.getDate())}/${pad(date.getMonth() + 1)}/${date.getFullYear()}`;
}
