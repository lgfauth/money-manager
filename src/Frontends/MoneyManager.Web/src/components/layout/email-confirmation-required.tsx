"use client";

import { useCallback, useEffect, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Loader2, LogOut, MailWarning, RefreshCw } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { FormErrorSummary } from "@/components/shared/form-error-summary";
import { useLogout } from "@/hooks/use-auth";
import { useResendEmailConfirmation } from "@/hooks/use-email-confirmation";
import { useUpdateEmail } from "@/hooks/use-profile";
import { updateEmailSchema, type UpdateEmailFormData } from "@/lib/validators";
import { useAuthStore } from "@/stores/auth-store";

/** Troca do e-mail na própria tela: o novo endereço ganha 7 dias e o uso volta na hora. */
function CorrectEmailForm({ onCancel }: { onCancel: () => void }) {
  const setEmailConfirmationRequired = useAuthStore((s) => s.setEmailConfirmationRequired);
  const updateEmail = useUpdateEmail();
  const {
    register,
    handleSubmit,
    formState: { errors, submitCount },
  } = useForm<UpdateEmailFormData>({ resolver: zodResolver(updateEmailSchema) });

  const onSubmit = async (data: UpdateEmailFormData) => {
    try {
      await updateEmail.mutateAsync({ newEmail: data.newEmail.trim(), password: data.password });
      // A API já deu o novo prazo: a próxima requisição passa sem novo login
      setEmailConfirmationRequired(false);
    } catch {
      // O hook mostra o erro
    }
  };

  return (
    // method="post": sem JS hidratado, o GET padrão levaria a senha para a URL
    <form method="post" onSubmit={handleSubmit(onSubmit)} noValidate className="space-y-3 text-left">
      <FormErrorSummary errors={errors} submitCount={submitCount} apiError={updateEmail.error} />
      <div className="space-y-1.5">
        <Label htmlFor="blocked-new-email">Novo e-mail</Label>
        <Input
          id="blocked-new-email"
          type="email"
          autoComplete="email"
          placeholder="seu@email.com"
          autoFocus
          {...register("newEmail")}
        />
        {errors.newEmail && <p className="text-sm text-destructive">{errors.newEmail.message}</p>}
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="blocked-password">Senha atual</Label>
        <Input
          id="blocked-password"
          type="password"
          autoComplete="current-password"
          {...register("password")}
        />
        {errors.password && <p className="text-sm text-destructive">{errors.password.message}</p>}
      </div>
      <p className="text-xs text-muted-foreground">
        Enviamos um link de confirmação para o novo endereço e você tem mais 7 dias para confirmar.
      </p>
      <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
        <Button type="button" variant="ghost" onClick={onCancel} disabled={updateEmail.isPending}>
          Cancelar
        </Button>
        <Button type="submit" disabled={updateEmail.isPending}>
          {updateEmail.isPending && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
          Salvar e-mail
        </Button>
      </div>
    </form>
  );
}

/**
 * Tela "Confirme seu e-mail", no lugar do dashboard, quando a API bloqueia por e-mail não confirmado
 * no prazo (403 `email_not_confirmed`): reenviar, conferir a confirmação, corrigir o e-mail e sair.
 */
export function EmailConfirmationRequired() {
  const email = useAuthStore((s) => s.user?.email);
  const refreshUser = useAuthStore((s) => s.refreshUser);
  const resend = useResendEmailConfirmation();
  const logout = useLogout();
  const [isChecking, setIsChecking] = useState(false);
  const [isCorrecting, setIsCorrecting] = useState(false);

  // Confirmou em outra aba ou no celular: ao voltar para esta aba, confere sem precisar clicar
  useEffect(() => {
    const onVisible = () => {
      if (document.visibilityState === "visible") void refreshUser();
    };
    document.addEventListener("visibilitychange", onVisible);
    return () => document.removeEventListener("visibilitychange", onVisible);
  }, [refreshUser]);

  const checkConfirmation = useCallback(async () => {
    setIsChecking(true);
    try {
      await refreshUser();
      // Confirmado: refreshUser já tirou o bloqueio e o layout volta ao dashboard
      if (useAuthStore.getState().user?.emailConfirmed === true) {
        toast.success("E-mail confirmado. Tudo liberado!");
      } else {
        toast.info("Ainda não recebemos a confirmação. Abra o link do e-mail mais recente.");
      }
    } finally {
      setIsChecking(false);
    }
  }, [refreshUser]);

  return (
    <div className="flex min-h-screen items-center justify-center bg-background p-4">
      <Card className="w-full max-w-md text-center shadow-xl">
        <CardHeader className="space-y-2">
          <div className="mx-auto flex h-16 w-16 items-center justify-center rounded-full bg-warning/10">
            <MailWarning className="h-8 w-8 text-warning" aria-hidden="true" />
          </div>
          <CardTitle className="text-xl">Confirme seu e-mail</CardTitle>
          <CardDescription>
            O prazo de 7 dias para confirmar terminou. Para continuar usando o MoneyManager, abra o
            link que enviamos para{" "}
            {email ? <span className="break-all font-medium text-foreground">{email}</span> : "o seu e-mail"}.
          </CardDescription>
        </CardHeader>

        <CardContent className="space-y-3">
          {isCorrecting ? (
            <CorrectEmailForm onCancel={() => setIsCorrecting(false)} />
          ) : (
            <>
              <Button
                type="button"
                className="w-full"
                onClick={() => resend.mutate()}
                disabled={resend.isPending}
              >
                {resend.isPending && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
                Reenviar e-mail
              </Button>
              <Button
                type="button"
                variant="outline"
                className="w-full"
                onClick={() => void checkConfirmation()}
                disabled={isChecking}
              >
                {isChecking ? (
                  <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />
                ) : (
                  <RefreshCw className="h-4 w-4" aria-hidden="true" />
                )}
                Já confirmei
              </Button>
              <p className="text-xs text-muted-foreground">
                Não encontrou? Confira a caixa de spam. Se o endereço estiver errado, corrija abaixo.
              </p>
            </>
          )}
        </CardContent>

        <CardFooter className="flex-col gap-2 sm:flex-row sm:justify-center">
          {!isCorrecting && (
            <Button type="button" variant="link" onClick={() => setIsCorrecting(true)}>
              Corrigir e-mail
            </Button>
          )}
          <Button type="button" variant="ghost" onClick={() => void logout()}>
            <LogOut className="h-4 w-4" aria-hidden="true" />
            Sair
          </Button>
        </CardFooter>
      </Card>
    </div>
  );
}
