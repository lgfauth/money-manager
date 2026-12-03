"use client";

import { cn } from "@/lib/utils";
import { FileUp, MoreHorizontal, Pencil, Trash2, Unplug } from "lucide-react";
import { toast } from "sonner";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import Image from "next/image";
import { FinancialEntityCard } from "@/components/shared/financial-entity-card";
import { BankSyncStatus } from "@/components/shared/bank-sync-status";
import { useMoneyPrivacy } from "@/hooks/use-money-privacy";
import type { BankSyncInfo } from "@/hooks/use-bank-sync-status";
import type { AccountResponseDto } from "@/types/account";

const accountTypeLabels: Record<string, string> = {
  Checking: "Conta Corrente",
  Savings: "Poupança",
  Investment: "Investimento",
  Cash: "Dinheiro",
};

/** Importação de extrato no item da conta; ausente em contas que não aceitam extrato (ex.: dinheiro). */
export interface AccountStatementImportAction {
  /** Motivo do bloqueio (conta sincronizada pelo Open Finance); null quando a importação está liberada. */
  blockedReason: string | null;
  onImport: () => void;
}

interface AccountCardProps {
  account: AccountResponseDto;
  syncInfo?: BankSyncInfo;
  onEdit: () => void;
  onDelete: () => void;
  onUnlink?: () => void;
  statementImport?: AccountStatementImportAction;
}

export function AccountCard({
  account,
  syncInfo,
  onEdit,
  onDelete,
  onUnlink,
  statementImport,
}: AccountCardProps) {
  const { formatMonetaryValue } = useMoneyPrivacy();
  const formattedBalance = formatMonetaryValue(account.balance, account.currency);

  return (
    <FinancialEntityCard
      indicator={
        syncInfo ? (
          syncInfo.bankLogo ? (
            <Image
              src={syncInfo.bankLogo}
              width={24}
              height={24}
              className="h-6 w-6 rounded-full object-contain shrink-0"
              alt=""
            />
          ) : (
            <span className="h-6 w-6 rounded-full bg-primary/20 flex items-center justify-center text-[11px] font-bold text-primary shrink-0">
              {syncInfo.bankName.charAt(0).toUpperCase()}
            </span>
          )
        ) : (
          <span
            className="h-3 w-3 rounded-full shrink-0"
            style={{ backgroundColor: account.color }}
          />
        )
      }
      name={account.name}
      accentColor={account.color}
      accentPosition="bottom"
      menuTrigger={
        <DropdownMenu>
          <DropdownMenuTrigger className="outline-none">
            <MoreHorizontal className="h-4 w-4 text-muted-foreground" />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            {syncInfo && onUnlink && (
              <DropdownMenuItem onClick={onUnlink}>
                <Unplug className="mr-2 h-4 w-4 text-amber-500" />
                Desvincular
              </DropdownMenuItem>
            )}
            <DropdownMenuItem onClick={onEdit}>
              <Pencil className="mr-2 h-4 w-4" />
              Editar
            </DropdownMenuItem>
            <DropdownMenuItem variant="destructive" onClick={onDelete}>
              <Trash2 className="mr-2 h-4 w-4" />
              Excluir
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      }
      syncBadge={syncInfo ? <BankSyncStatus syncInfo={syncInfo} /> : undefined}
      action={statementImport ? <StatementImportButton {...statementImport} accountId={account.id} /> : undefined}
    >
      <div>
        <p
          className={cn(
            "text-xl font-bold",
            account.balance >= 0 ? "text-income" : "text-expense"
          )}
        >
          {formattedBalance}
        </p>
        <Badge variant="secondary" className="mt-1 text-[10px]">
          {accountTypeLabels[account.type] ?? account.type}
        </Badge>
      </div>
    </FinancialEntityCard>
  );
}

/**
 * Botão "Importar extrato" do item da conta. Em conta sincronizada fica com aparência de desabilitado
 * mas continua focável: ao tocar, explica o motivo (um botão `disabled` não daria o aviso no celular).
 */
function StatementImportButton({
  accountId,
  blockedReason,
  onImport,
}: AccountStatementImportAction & { accountId: string }) {
  const reasonId = `statement-import-blocked-${accountId}`;
  return (
    <>
      <Button
        type="button"
        variant="ghost"
        size="sm"
        aria-disabled={blockedReason ? true : undefined}
        aria-describedby={blockedReason ? reasonId : undefined}
        title={blockedReason ?? undefined}
        className={cn("h-7 px-2 text-xs", blockedReason && "cursor-not-allowed opacity-50")}
        onClick={() => {
          if (blockedReason) toast.info(blockedReason, { id: reasonId });
          else onImport();
        }}
      >
        <FileUp className="mr-1 h-3.5 w-3.5" />
        Importar extrato
      </Button>
      {blockedReason && (
        <span id={reasonId} className="sr-only">
          {blockedReason}
        </span>
      )}
    </>
  );
}
