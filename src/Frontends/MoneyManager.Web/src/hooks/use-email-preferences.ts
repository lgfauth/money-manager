"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { apiClient } from "@/lib/api-client";
import { queryKeys } from "@/lib/query-client";
import type { InactivityReminderOptOutRequestDto, InactivityRemindersDto } from "@/types/settings";

/**
 * Desativa os lembretes de ausência pelo token do link do e-mail (funciona sem sessão). O mesmo
 * link pode ser usado de novo enquanto valer: a API mantém a data original. Quem chama mostra o
 * resultado; erros trazem o código do motivo (`getApiErrorCode`).
 */
export function useInactivityReminderOptOut() {
  const qc = useQueryClient();

  return useMutation({
    mutationFn: (data: InactivityReminderOptOutRequestDto) =>
      apiClient.post<InactivityRemindersDto>(
        "/api/email-preferences/inactivity-reminders/opt-out",
        data,
      ),
    // Com sessão aberta, as configurações mostram o interruptor atualizado. O token pode ser de
    // outra conta, por isso as configurações são lidas de novo em vez de alteradas aqui.
    onSuccess: () => qc.invalidateQueries({ queryKey: queryKeys.settings }),
  });
}
