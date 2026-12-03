"use client";

import { useEffect, useRef } from "react";
import { usePathname, useRouter } from "next/navigation";
import { useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { useRecentStatementImports } from "@/hooks/use-statement-imports";
import { queryKeys } from "@/lib/query-client";
import { isReadingStatementImport, statementImportHref } from "@/lib/statement-import";
import type {
  AccountStatementImportResponseDto,
  StatementImportStatus,
} from "@/types/statement-import";

/**
 * Avisa por toast, em qualquer tela do dashboard, quando a leitura de um extrato termina: sai da
 * fila ou da leitura para "aguardando revisão" ou "falhou". Compara cada consulta da lista com a
 * anterior: a primeira consulta (ao abrir ou recarregar a página) só registra os estados, então
 * nada é avisado de novo. Não avisa se o usuário já viu a mudança na tela da importação. O OFX,
 * lido na hora do envio, já chega pronto e não gera aviso.
 */
export function StatementImportWatcher() {
  const { data } = useRecentStatementImports();
  const pathname = usePathname();
  const router = useRouter();
  const qc = useQueryClient();

  const previousStatuses = useRef<Map<string, StatementImportStatus> | null>(null);
  const pathnameRef = useRef(pathname);

  useEffect(() => {
    pathnameRef.current = pathname;
  }, [pathname]);

  useEffect(() => {
    if (!data) return;
    const previous = previousStatuses.current;
    previousStatuses.current = new Map(data.map((job) => [job.id, job.status]));
    if (!previous) return;

    for (const job of data) {
      // Só a leitura gera aviso: uma confirmação que volta para a revisão não é "pronto"
      if (!isReadingStatementImport(previous.get(job.id))) continue;
      if (job.status !== "AwaitingReview" && job.status !== "Failed") continue;

      // Na tela da importação a própria tela mostra a mudança
      if (pathnameRef.current === statementImportHref(job.id)) continue;
      const detail = qc.getQueryData<AccountStatementImportResponseDto>(
        queryKeys.statementImport(job.id)
      );
      if (detail?.status === job.status) continue;

      notifyTransition(job, () => router.push(statementImportHref(job.id)));
    }
  }, [data, qc, router]);

  return null;
}

function notifyTransition(job: AccountStatementImportResponseDto, open: () => void) {
  // O id evita toast duplicado da mesma transição
  const id = `statement-import-${job.id}-${job.status}`;

  if (job.status === "AwaitingReview") {
    const count = job.items.length;
    toast.success(
      `Extrato pronto para revisão — ${count === 1 ? "1 lançamento" : `${count} lançamentos`}`,
      {
        id,
        description: "Confira os lançamentos antes de cadastrar.",
        duration: 10_000,
        action: { label: "Revisar", onClick: open },
      }
    );
    return;
  }

  toast.error("Não foi possível ler o extrato", {
    id,
    description: job.errorMessage ?? "Ocorreu um erro ao ler os arquivos enviados.",
    duration: 10_000,
    action: { label: "Ver detalhes", onClick: open },
  });
}
