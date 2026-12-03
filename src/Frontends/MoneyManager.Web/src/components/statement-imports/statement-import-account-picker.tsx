"use client";

import { Check, Link2 } from "lucide-react";
import { cn } from "@/lib/utils";
import { statementAccountTypeLabels } from "@/lib/statement-import";
import type { StatementImportAccountResponseDto } from "@/types/statement-import";

interface StatementImportAccountPickerProps {
  accounts: StatementImportAccountResponseDto[];
  value: string | null;
  onChange: (accountId: string) => void;
  disabled?: boolean;
}

/**
 * Escolha da conta do extrato. Contas sincronizadas pelo Open Finance aparecem desabilitadas, com
 * o motivo, para o usuário entender por que não pode escolhê-las.
 */
export function StatementImportAccountPicker({
  accounts,
  value,
  onChange,
  disabled,
}: StatementImportAccountPickerProps) {
  return (
    <div role="radiogroup" aria-label="Conta do extrato" className="grid gap-2 sm:grid-cols-2">
      {accounts.map((account) => {
        const selected = account.id === value;
        const blocked = account.isSyncedByOpenFinance;
        const reasonId = `statement-account-blocked-${account.id}`;
        return (
          <button
            key={account.id}
            type="button"
            role="radio"
            aria-checked={selected}
            aria-describedby={blocked ? reasonId : undefined}
            disabled={disabled || blocked}
            onClick={() => onChange(account.id)}
            className={cn(
              "flex min-w-0 items-start gap-3 rounded-xl border bg-card p-3 text-left transition-colors",
              "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring",
              "disabled:cursor-not-allowed",
              blocked ? "opacity-70" : "disabled:opacity-60",
              selected ? "border-primary ring-1 ring-primary" : !blocked && "hover:bg-muted/50"
            )}
          >
            <span
              className="mt-0.5 h-8 w-1.5 shrink-0 rounded-full"
              style={{ backgroundColor: account.color }}
              aria-hidden
            />
            <span className="min-w-0 flex-1">
              <span className="block truncate font-medium">{account.name}</span>
              <span className="block text-xs text-muted-foreground">
                {statementAccountTypeLabels[account.type] ?? account.type}
              </span>
              {blocked && account.blockedReason && (
                <span id={reasonId} className="mt-1 flex gap-1 text-xs text-muted-foreground">
                  <Link2 className="mt-0.5 h-3 w-3 shrink-0" aria-hidden />
                  {account.blockedReason}
                </span>
              )}
            </span>
            {!blocked && (
              <span
                className={cn(
                  "flex h-5 w-5 shrink-0 items-center justify-center rounded-full border",
                  selected
                    ? "border-primary bg-primary text-primary-foreground"
                    : "border-muted-foreground/40"
                )}
                aria-hidden
              >
                {selected && <Check className="h-3 w-3" />}
              </span>
            )}
          </button>
        );
      })}
    </div>
  );
}
