"use client";

import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { apiClient } from "@/lib/api-client";
import { queryKeys } from "@/lib/query-client";
import { toast } from "sonner";
import type { InactivityRemindersDto, UserSettingsDto } from "@/types/settings";

export function useSettings() {
  return useQuery({
    queryKey: queryKeys.settings,
    queryFn: () => apiClient.get<UserSettingsDto>("/api/settings"),
  });
}

export function useUpdateSettings() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (data: Partial<UserSettingsDto>) =>
      apiClient.put<UserSettingsDto>("/api/settings", data),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: queryKeys.settings });
      toast.success("Configurações salvas");
    },
    onError: () => toast.error("Erro ao salvar configurações"),
  });
}

/**
 * Liga ou desliga os lembretes de ausência por e-mail. A preferência tem endpoint próprio
 * (o `PUT /api/settings` não a altera). O interruptor muda na hora e volta ao valor anterior
 * se a API recusar.
 */
export function useUpdateInactivityReminders() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (enabled: boolean) =>
      apiClient.put<InactivityRemindersDto>("/api/settings/inactivity-reminders", { enabled }),
    onMutate: async (enabled) => {
      await qc.cancelQueries({ queryKey: queryKeys.settings });
      const previous = qc.getQueryData<UserSettingsDto>(queryKeys.settings);
      if (previous) {
        qc.setQueryData<UserSettingsDto>(queryKeys.settings, {
          ...previous,
          inactivityRemindersDisabledAt: enabled
            ? null
            : (previous.inactivityRemindersDisabledAt ?? new Date().toISOString()),
        });
      }
      return { previous };
    },
    onSuccess: (result) => {
      qc.setQueryData<UserSettingsDto>(queryKeys.settings, (current) =>
        current ? { ...current, inactivityRemindersDisabledAt: result.disabledAt } : current,
      );
      toast.success(result.enabled ? "Lembretes por e-mail ativados" : "Lembretes por e-mail desativados");
    },
    onError: (_error, _enabled, context) => {
      if (context?.previous) {
        qc.setQueryData(queryKeys.settings, context.previous);
      }
      toast.error("Não foi possível alterar os lembretes por e-mail");
    },
  });
}
