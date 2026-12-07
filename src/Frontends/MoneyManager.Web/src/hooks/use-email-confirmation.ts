"use client";

import { useMutation } from "@tanstack/react-query";
import { toast } from "sonner";
import { apiClient } from "@/lib/api-client";
import { getApiErrorMessage } from "@/lib/api-errors";
import { useAuthStore } from "@/stores/auth-store";
import type {
  ConfirmEmailRequestDto,
  ConfirmEmailResponseDto,
  ResendEmailConfirmationResponseDto,
} from "@/types/api";

/**
 * Confirma o e-mail pelo token do link (funciona sem sessão). Quem chama mostra o resultado;
 * erros trazem o código do motivo (`getApiErrorCode`).
 */
export function useConfirmEmail() {
  const refreshUser = useAuthStore((s) => s.refreshUser);

  return useMutation({
    mutationFn: (data: ConfirmEmailRequestDto) =>
      apiClient.post<ConfirmEmailResponseDto>("/api/auth/confirm-email", data),
    // Logado, o aviso de confirmação some sem novo login
    onSuccess: () => refreshUser(),
  });
}

/** Pede um novo link de confirmação; o limite de envios volta com o tempo de espera. */
export function useResendEmailConfirmation() {
  const refreshUser = useAuthStore((s) => s.refreshUser);

  return useMutation({
    mutationFn: () =>
      apiClient.post<ResendEmailConfirmationResponseDto>("/api/auth/resend-confirmation"),
    onSuccess: (response) => {
      if (response?.status === "AlreadyConfirmed") {
        toast.success("Seu e-mail já está confirmado.");
        void refreshUser();
        return;
      }

      const email = useAuthStore.getState().user?.email;
      toast.success(
        email
          ? `Enviamos um link de confirmação para ${email}. Use sempre o mais recente.`
          : "Enviamos um link de confirmação. Use sempre o mais recente."
      );
    },
    onError: (error) =>
      toast.error(getApiErrorMessage(error, "Não foi possível reenviar o e-mail. Tente novamente.")),
  });
}
