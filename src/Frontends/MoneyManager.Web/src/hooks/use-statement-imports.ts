"use client";

import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { apiClient } from "@/lib/api-client";
import { ApiClientError, createApiClientError, getApiErrorMessage } from "@/lib/api-errors";
import { useAuthStore } from "@/stores/auth-store";
import { useStatementImportDraftStore } from "@/stores/statement-import-draft-store";
import { invalidateFinancialSummaries, queryKeys } from "@/lib/query-client";
import { withInferredContentType } from "@/lib/invoice-import";
import {
  STATEMENT_IMPORT_DETAIL_POLL_MS,
  STATEMENT_IMPORT_LIST_POLL_MS,
  STATEMENT_IMPORT_NETWORK_ERROR,
  STATEMENT_IMPORT_UPLOAD_ERROR_FALLBACKS,
  STATEMENT_IMPORT_UPLOAD_FALLBACK,
  isActiveStatementImport,
} from "@/lib/statement-import";
import type {
  AccountStatementImportResponseDto,
  ConfirmStatementImportRequest,
  StatementImportAccountResponseDto,
} from "@/types/statement-import";

const BASE_PATH = "/api/account-statement-imports";
const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "";

/**
 * Importação de extrato por id. Enquanto o job está ativo (na fila, lendo ou cadastrando),
 * consulta a API periodicamente; em estado final para sozinho.
 */
export function useStatementImport(id: string | undefined) {
  return useQuery({
    queryKey: id ? queryKeys.statementImport(id) : ["statement-imports", "none"],
    queryFn: () => apiClient.get<AccountStatementImportResponseDto>(`${BASE_PATH}/${id}`),
    enabled: !!id,
    staleTime: 0,
    refetchOnWindowFocus: true,
    refetchInterval: (query) =>
      isActiveStatementImport(query.state.data?.status) ? STATEMENT_IMPORT_DETAIL_POLL_MS : false,
  });
}

/**
 * As importações de extrato mais recentes do usuário (até 20, definidas pela API). Alimenta a lista,
 * o indicador do header e os avisos de leitura concluída; consulta periodicamente só com job ativo.
 */
export function useRecentStatementImports() {
  return useQuery({
    queryKey: queryKeys.statementImports,
    queryFn: () => apiClient.get<AccountStatementImportResponseDto[]>(BASE_PATH),
    staleTime: 0,
    refetchOnWindowFocus: true,
    refetchInterval: (query) =>
      query.state.data?.some((job) => isActiveStatementImport(job.status))
        ? STATEMENT_IMPORT_LIST_POLL_MS
        : false,
  });
}

/**
 * Contas que aceitam extrato (corrente, poupança e investimento), com a indicação de sincronizada
 * pelo Open Finance e o motivo do bloqueio.
 */
export function useStatementImportAccounts() {
  return useQuery({
    queryKey: queryKeys.statementImportAccounts,
    queryFn: () =>
      apiClient.get<StatementImportAccountResponseDto[]>(`${BASE_PATH}/accounts`),
  });
}

/**
 * Confirma a importação: cadastra na conta os lançamentos escolhidos (já editados). Erros (400 com
 * a lista de problemas, 409 de estado ou conta sincronizada) ficam com quem chama.
 */
export function useConfirmStatementImport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, data }: { id: string; data: ConfirmStatementImportRequest }) =>
      apiClient.post<AccountStatementImportResponseDto>(`${BASE_PATH}/${id}/confirm`, data),
    onSuccess: (result) => {
      qc.setQueryData(queryKeys.statementImport(result.id), result);
      useStatementImportDraftStore.getState().clearDraft(result.id);
      qc.invalidateQueries({ queryKey: queryKeys.statementImports, exact: true });
      // Transações e saldo da conta mudaram
      qc.invalidateQueries({ queryKey: queryKeys.accounts });
      qc.invalidateQueries({ queryKey: queryKeys.statementImportAccounts });
      qc.invalidateQueries({ queryKey: ["transactions"] });
      invalidateFinancialSummaries(qc);
      const created = result.result?.createdCount ?? 0;
      toast.success(
        created === 1 ? "1 lançamento importado" : `${created} lançamentos importados`
      );
    },
    onError: (error, { id }) => {
      // 409: confirmada em outra aba ou conta sincronizada — recarrega para a tela refletir o estado
      if (error instanceof ApiClientError && error.statusCode === 409) {
        qc.invalidateQueries({ queryKey: queryKeys.statementImport(id) });
        qc.invalidateQueries({ queryKey: queryKeys.statementImportAccounts });
        toast.error(error.message);
      }
    },
  });
}

/** Descarta uma importação que falhou ou aguarda revisão. */
export function useDiscardStatementImport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => apiClient.delete<void>(`${BASE_PATH}/${id}`),
    onSuccess: (_data, id) => {
      useStatementImportDraftStore.getState().clearDraft(id);
      // A API não devolve importações descartadas (404): marca no cache para a tela mostrar
      // "Descartado" em vez de "não encontrada"
      qc.setQueryData<AccountStatementImportResponseDto>(queryKeys.statementImport(id), (old) =>
        old ? { ...old, status: "Discarded" } : old
      );
      qc.invalidateQueries({ queryKey: queryKeys.statementImports, exact: true });
      toast.success("Importação descartada");
    },
    onError: (error, id) => {
      // 409: o estado mudou (ex.: confirmada em outra aba) — recarrega para mostrar o atual
      qc.invalidateQueries({ queryKey: queryKeys.statementImport(id) });
      toast.error(getApiErrorMessage(error, "Não foi possível descartar a importação"));
    },
  });
}

/** Erro de rede no envio (sem resposta da API): a tela mantém os arquivos para nova tentativa. */
export class StatementImportNetworkError extends Error {
  constructor() {
    super(STATEMENT_IMPORT_NETWORK_ERROR);
    this.name = "StatementImportNetworkError";
  }
}

function parseXhrBody(xhr: XMLHttpRequest): unknown {
  const text = xhr.responseText;
  if (!text) return null;
  const contentType = xhr.getResponseHeader("content-type") ?? "";
  // Páginas de erro HTML (ex.: 413 do proxy) não trazem mensagem útil
  if (contentType.includes("text/html") || text.trimStart().startsWith("<")) return null;
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

/**
 * Envia o extrato em multipart (`accountId` + `files`). Usa XMLHttpRequest, como a importação de
 * fatura, para informar o progresso do envio.
 */
function uploadStatementImport(
  accountId: string,
  files: File[],
  onProgress: (percent: number) => void
): Promise<AccountStatementImportResponseDto> {
  return new Promise((resolve, reject) => {
    const formData = new FormData();
    formData.append("accountId", accountId);
    // Sem o tipo informado pelo navegador, PDF e imagens seguiriam como octet-stream e seriam recusados
    for (const file of files.map(withInferredContentType)) formData.append("files", file, file.name);

    const xhr = new XMLHttpRequest();
    xhr.open("POST", `${API_URL}${BASE_PATH}`);
    xhr.withCredentials = true;
    // Mesmo critério do apiClient: Bearer para navegadores que bloqueiam cookie cross-origin
    const token = useAuthStore.getState().token;
    if (token) xhr.setRequestHeader("Authorization", `Bearer ${token}`);

    xhr.upload.onprogress = (event) => {
      if (event.lengthComputable) onProgress(Math.round((event.loaded / event.total) * 100));
    };
    xhr.onerror = () => reject(new StatementImportNetworkError());
    xhr.ontimeout = () => reject(new StatementImportNetworkError());
    xhr.onload = () => {
      const body = parseXhrBody(xhr);
      if (xhr.status === 401) {
        useAuthStore.getState().logout();
        // Fora de componente (sem router), mesmo tratamento de sessão expirada do apiClient
        // eslint-disable-next-line @next/next/no-location-assign-relative-destination
        window.location.href = "/login";
        reject(createApiClientError(401, "Sessão expirada. Faça login novamente."));
        return;
      }
      if (xhr.status < 200 || xhr.status >= 300) {
        reject(
          createApiClientError(
            xhr.status,
            body,
            STATEMENT_IMPORT_UPLOAD_ERROR_FALLBACKS[xhr.status] ?? STATEMENT_IMPORT_UPLOAD_FALLBACK
          )
        );
        return;
      }
      resolve(body as AccountStatementImportResponseDto);
    };

    xhr.send(formData);
  });
}

/**
 * Cria a importação. O OFX é lido na própria requisição e a resposta já traz a revisão pronta; PDF,
 * imagens e planilha voltam na fila (`202`) e são lidos pelo Worker. Expõe o progresso do envio; os
 * erros ficam com quem chama, que mantém os arquivos escolhidos.
 */
export function useCreateStatementImport() {
  const qc = useQueryClient();
  const [progress, setProgress] = useState(0);

  const mutation = useMutation({
    mutationFn: ({ accountId, files }: { accountId: string; files: File[] }) => {
      setProgress(0);
      return uploadStatementImport(accountId, files, setProgress);
    },
    onSuccess: (created) => {
      if (created?.id) qc.setQueryData(queryKeys.statementImport(created.id), created);
      qc.invalidateQueries({ queryKey: queryKeys.statementImports, exact: true });
    },
    onError: (error) => {
      // 404 (conta removida) ou 409 (sincronizada/importação ativa): atualiza as listas
      if (error instanceof ApiClientError && (error.statusCode === 404 || error.statusCode === 409)) {
        qc.invalidateQueries({ queryKey: queryKeys.statementImportAccounts });
        qc.invalidateQueries({ queryKey: queryKeys.statementImports, exact: true });
      }
    },
  });

  return { ...mutation, progress };
}
