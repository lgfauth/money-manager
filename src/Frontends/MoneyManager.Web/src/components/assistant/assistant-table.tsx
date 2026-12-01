"use client";

import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import { formatCellValue } from "@/lib/assistant-display";
import type { AssistantDisplayBlockDto } from "@/types/assistant";
import { AssistantSource } from "./assistant-source";

interface AssistantTableProps {
  block: AssistantDisplayBlockDto;
  onNavigate?: () => void;
}

/**
 * Tabela montada a partir do resultado de uma ferramenta (evento tool_end), não do texto do
 * modelo. Valores em dinheiro respeitam o modo de ocultar valores.
 */
export function AssistantTable({ block, onNavigate }: AssistantTableProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const formatMoney = (amount: number, currency?: string) => formatMonetaryValue(amount, currency);

  return (
    <div className="space-y-1.5">
      <p className="text-xs font-medium text-muted-foreground">{block.title}</p>
      {block.rows.length > 0 && (
        <div className="overflow-x-auto rounded-lg border">
          <table className="w-full text-xs">
            <thead className="bg-muted/50">
              <tr>
                {block.columns.map((column) => (
                  <th
                    key={column.key}
                    scope="col"
                    className={`whitespace-nowrap px-2 py-1.5 font-medium ${
                      column.kind === "text" ? "text-left" : "text-right"
                    }`}
                  >
                    {column.label}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {block.rows.map((row, index) => (
                <tr key={index} className="border-t">
                  {block.columns.map((column) => (
                    <td
                      key={column.key}
                      className={`px-2 py-1.5 ${
                        column.kind === "text" ? "text-left" : "whitespace-nowrap text-right tabular-nums"
                      }`}
                    >
                      {formatCellValue(row[column.key], column.kind, formatMoney, row.currency)}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {block.source && <AssistantSource source={block.source} onNavigate={onNavigate} />}
    </div>
  );
}
