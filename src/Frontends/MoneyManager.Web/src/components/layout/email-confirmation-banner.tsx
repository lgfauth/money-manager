"use client";

import { Loader2, MailWarning } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useResendEmailConfirmation } from "@/hooks/use-email-confirmation";
import {
  describeConfirmationDeadline,
  getDaysUntilDeadline,
} from "@/lib/email-confirmation";
import { useAuthStore } from "@/stores/auth-store";

/**
 * Aviso fixo enquanto o e-mail da conta não estiver confirmado, com o botão de reenviar o link e,
 * para quem tem prazo, os dias restantes. Some sozinho quando `/api/auth/me` informa a confirmação.
 */
export function EmailConfirmationBanner() {
  const user = useAuthStore((s) => s.user);
  const resend = useResendEmailConfirmation();

  // Só aparece quando a API informa explicitamente que o e-mail não foi confirmado
  if (!user || user.emailConfirmed !== false) return null;

  const daysLeft = getDaysUntilDeadline(user.emailConfirmationDeadline);
  const deadlineText = describeConfirmationDeadline(daysLeft);
  // Sem prazo: conta criada antes da confirmação de e-mail, que nunca recebeu um link
  const neverSent = daysLeft === null;

  return (
    <div
      role="status"
      className="flex flex-col gap-3 border-b border-warning/30 bg-warning/10 px-4 py-3 text-sm sm:flex-row sm:items-center md:px-6"
    >
      <div className="flex flex-1 items-start gap-3">
        <MailWarning className="mt-0.5 h-4 w-4 shrink-0 text-warning" aria-hidden="true" />
        <div className="min-w-0">
          <p className="font-medium text-foreground">Confirme seu e-mail</p>
          <p className="text-muted-foreground">
            {neverSent ? "Receba o link de confirmação em " : "Enviamos um link de confirmação para "}
            <span className="break-all font-medium text-foreground">{user.email}</span>.
            {deadlineText && <> {deadlineText}</>}
          </p>
        </div>
      </div>
      <Button
        type="button"
        variant="outline"
        size="sm"
        className="shrink-0 self-start sm:self-auto"
        onClick={() => resend.mutate()}
        disabled={resend.isPending}
      >
        {resend.isPending && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
        {neverSent ? "Enviar link" : "Reenviar e-mail"}
      </Button>
    </div>
  );
}
