"use client";

import { useMemo, useState } from "react";
import { AlertTriangle, Link2, Pencil, Search } from "lucide-react";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { cn } from "@/lib/utils";
import { formatDateOnly } from "@/lib/dates";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import {
  isBlockingItemWarning,
  itemWarningTexts,
  matchStatusLabels,
  statementReviewGroupTexts,
  type StatementReviewGroup,
  type StatementReviewItemState,
} from "@/lib/statement-import";
import type {
  StatementImportItemResponseDto,
  StatementImportWarningCode,
} from "@/types/statement-import";

/** Lançamento pronto para exibir: dados lidos, valores atuais, grupo e alertas recalculados. */
export interface StatementReviewRow {
  item: StatementImportItemResponseDto;
  state: StatementReviewItemState;
  group: StatementReviewGroup;
  warnings: StatementImportWarningCode[];
  hasBlocking: boolean;
  categoryName: string | null;
  /** Problema apontado pelo servidor na última tentativa de confirmação. */
  serverError: string | null;
}

const GROUPS: StatementReviewGroup[] = ["new", "possibleDuplicate", "registered"];

interface StatementImportItemsProps {
  rows: StatementReviewRow[];
  onToggle: (itemId: string) => void;
  onSetSelected: (itemIds: string[], selected: boolean) => void;
  onEdit: (itemId: string) => void;
}

const normalize = (text: string) =>
  text.normalize("NFD").replace(/\p{Mn}/gu, "").toLowerCase();

/** Lançamentos do extrato em três grupos: novos, possíveis duplicados e já cadastrados. */
export function StatementImportItems({ rows, onToggle, onSetSelected, onEdit }: StatementImportItemsProps) {
  const counts = useMemo(() => {
    const result: Record<StatementReviewGroup, number> = { new: 0, possibleDuplicate: 0, registered: 0 };
    for (const row of rows) result[row.group]++;
    return result;
  }, [rows]);

  // Começa pelos novos; sem nenhum, pelo primeiro grupo com lançamentos
  const [group, setGroup] = useState<StatementReviewGroup>(
    () => GROUPS.find((g) => counts[g] > 0) ?? "new"
  );
  const [search, setSearch] = useState("");

  const visible = useMemo(() => {
    const term = normalize(search.trim());
    return rows.filter(
      (row) => row.group === group && (!term || normalize(row.state.description).includes(term))
    );
  }, [rows, group, search]);

  const readOnly = group === "registered";
  const selectableVisible = readOnly ? [] : visible.map((r) => r.item.id);
  const allVisibleSelected =
    selectableVisible.length > 0 && visible.every((r) => r.state.selected);
  const selectedInGroup = (g: StatementReviewGroup) =>
    rows.filter((r) => r.group === g && r.state.selected).length;

  return (
    <section className="space-y-3" aria-labelledby="statement-import-items-title">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <h2 id="statement-import-items-title" className="text-base font-semibold">
            Lançamentos
          </h2>
          <p className="text-sm text-muted-foreground">
            Marque o que deve entrar na conta. Toque em um lançamento para corrigir.
          </p>
        </div>
        <div className="relative sm:w-64">
          <Search
            className="pointer-events-none absolute top-1/2 left-2.5 h-4 w-4 -translate-y-1/2 text-muted-foreground"
            aria-hidden
          />
          <Input
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Buscar descrição"
            aria-label="Buscar lançamento pela descrição"
            className="pl-8"
          />
        </div>
      </div>

      <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Grupos de lançamentos">
        {GROUPS.map((g) => (
          <Button
            key={g}
            type="button"
            size="sm"
            variant={group === g ? "default" : "outline"}
            onClick={() => setGroup(g)}
            aria-pressed={group === g}
          >
            {statementReviewGroupTexts[g].label} ({counts[g]})
            {g !== "registered" && counts[g] > 0 && (
              <span className="sr-only">, {selectedInGroup(g)} selecionados</span>
            )}
          </Button>
        ))}
        {selectableVisible.length > 0 && (
          <Button
            type="button"
            size="sm"
            variant="ghost"
            onClick={() => onSetSelected(selectableVisible, !allVisibleSelected)}
          >
            {allVisibleSelected ? "Desmarcar exibidos" : "Marcar exibidos"}
          </Button>
        )}
      </div>

      <p className="text-sm text-muted-foreground">{statementReviewGroupTexts[group].description}</p>

      {visible.length === 0 ? (
        <p className="rounded-xl border bg-card p-6 text-center text-sm text-muted-foreground">
          {search.trim() ? "Nenhum lançamento encontrado neste grupo." : "Nenhum lançamento neste grupo."}
        </p>
      ) : (
        <>
          {/* Desktop: tabela */}
          <div className="hidden rounded-xl border bg-card md:block">
            <Table>
              <TableHeader>
                <TableRow>
                  {!readOnly && (
                    <TableHead className="w-10">
                      <span className="sr-only">Importar</span>
                    </TableHead>
                  )}
                  <TableHead className="w-28">Data</TableHead>
                  <TableHead>Descrição</TableHead>
                  {!readOnly && <TableHead className="w-40">Categoria</TableHead>}
                  <TableHead className="w-36 text-right">Valor</TableHead>
                  {!readOnly && (
                    <TableHead className="w-12">
                      <span className="sr-only">Editar</span>
                    </TableHead>
                  )}
                </TableRow>
              </TableHeader>
              <TableBody>
                {visible.map((row) => (
                  <TableRow
                    key={row.item.id}
                    className={cn(!readOnly && !row.state.selected && "text-muted-foreground")}
                  >
                    {!readOnly && (
                      <TableCell>
                        <RowCheckbox row={row} onToggle={onToggle} />
                      </TableCell>
                    )}
                    <TableCell className="whitespace-nowrap">
                      {formatDateOnly(row.state.date || null)}
                    </TableCell>
                    <TableCell className="whitespace-normal">
                      <RowDetails row={row} />
                    </TableCell>
                    {!readOnly && (
                      <TableCell className="truncate">{row.categoryName ?? "—"}</TableCell>
                    )}
                    <TableCell className="text-right">
                      <RowAmount state={row.state} />
                    </TableCell>
                    {!readOnly && (
                      <TableCell>
                        <Button
                          type="button"
                          size="icon-sm"
                          variant="ghost"
                          aria-label={`Editar ${row.state.description || "lançamento"}`}
                          onClick={() => onEdit(row.item.id)}
                        >
                          <Pencil className="h-4 w-4" />
                        </Button>
                      </TableCell>
                    )}
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>

          {/* Celular: lista de cartões */}
          <ul className="space-y-2 md:hidden">
            {visible.map((row) => (
              <li
                key={row.item.id}
                className={cn(
                  "flex gap-3 rounded-xl border bg-card p-3",
                  !readOnly && !row.state.selected && "text-muted-foreground"
                )}
              >
                {!readOnly && <RowCheckbox row={row} onToggle={onToggle} />}
                {readOnly ? (
                  <div className="min-w-0 flex-1">
                    <MobileRowContent row={row} />
                  </div>
                ) : (
                  <button
                    type="button"
                    className="min-w-0 flex-1 text-left"
                    onClick={() => onEdit(row.item.id)}
                  >
                    <MobileRowContent row={row} />
                  </button>
                )}
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

function MobileRowContent({ row }: { row: StatementReviewRow }) {
  return (
    <>
      <div className="flex items-start justify-between gap-2">
        <RowDetails row={row} />
        <RowAmount state={row.state} />
      </div>
      <p className="mt-1 text-xs text-muted-foreground">
        {formatDateOnly(row.state.date || null)}
        {row.group !== "registered" && row.categoryName && ` · ${row.categoryName}`}
      </p>
    </>
  );
}

function RowCheckbox({ row, onToggle }: { row: StatementReviewRow; onToggle: (id: string) => void }) {
  return (
    <input
      type="checkbox"
      className="mt-1 h-4 w-4 shrink-0 accent-primary"
      checked={row.state.selected}
      onChange={() => onToggle(row.item.id)}
      aria-label={`Importar ${row.state.description || "lançamento"}`}
    />
  );
}

function RowAmount({ state }: { state: StatementReviewItemState }) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const isIncome = state.type === "Income";
  return (
    <span
      className={cn(
        "shrink-0 font-medium whitespace-nowrap",
        isIncome ? "text-income" : "text-expense"
      )}
    >
      {isIncome ? "+ " : "− "}
      {formatMonetaryValue(state.amount)}
    </span>
  );
}

function RowDetails({ row }: { row: StatementReviewRow }) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const matched = row.item.matchedTransaction;

  return (
    <div className="min-w-0 space-y-1">
      <p className="font-medium break-words text-foreground">
        {row.state.description || <span className="italic">Sem descrição</span>}
        {row.item.matchStatus === "AlreadyImported" && (
          <Badge variant="outline" className="ml-2">
            {matchStatusLabels.AlreadyImported}
          </Badge>
        )}
      </p>
      {matched && row.group !== "new" && (
        <p className="flex gap-1 text-xs text-muted-foreground">
          <Link2 className="mt-0.5 h-3 w-3 shrink-0" aria-hidden />
          <span>
            {row.group === "registered" ? "Na conta: " : "Parecida na conta: "}
            {formatDateOnly(matched.date)} · {matched.description || "Sem descrição"} ·{" "}
            {formatMonetaryValue(matched.amount)}
          </span>
        </p>
      )}
      {row.group !== "registered" && row.warnings.length > 0 && (
        <div className="flex flex-wrap gap-1">
          {row.warnings.map((code) => {
            const blocking = isBlockingItemWarning(code);
            return (
              <Badge
                key={code}
                variant="outline"
                title={itemWarningTexts[code]?.help}
                className={cn(
                  blocking
                    ? "border-expense/30 bg-expense/10 text-expense"
                    : "border-amber-500/30 bg-amber-500/10 text-amber-700 dark:text-amber-400"
                )}
              >
                {blocking && <AlertTriangle aria-hidden />}
                {itemWarningTexts[code]?.label ?? code}
              </Badge>
            );
          })}
        </div>
      )}
      {row.serverError && (
        <p role="alert" className="text-xs text-expense">
          {row.serverError}
        </p>
      )}
    </div>
  );
}
