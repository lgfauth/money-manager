"use client";

import { Suspense, useEffect, useRef } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { CheckCircle, Loader2, MailWarning } from "lucide-react";
import { Button, buttonVariants } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { useConfirmEmail, useResendEmailConfirmation } from "@/hooks/use-email-confirmation";
import { ApiClientError, getApiErrorCode } from "@/lib/api-errors";
import {
  getConfirmEmailErrorContent,
  isConfirmEmailLinkError,
  type ConfirmEmailErrorContent,
} from "@/lib/email-confirmation";
import { useAuthStore } from "@/stores/auth-store";

const RATE_LIMITED_CONTENT: ConfirmEmailErrorContent = {
  title: "Muitas tentativas seguidas",
  description: "Aguarde um minuto e tente novamente.",
};

function PageShell({ children }: { children: React.ReactNode }) {
  return (
    <div className="flex min-h-screen items-center justify-center p-4">
      <Card className="w-full max-w-md text-center shadow-xl">{children}</Card>
    </div>
  );
}

function LoadingState() {
  return (
    <PageShell>
      <CardContent className="flex flex-col items-center gap-3 py-10">
        <Loader2 className="h-8 w-8 animate-spin text-primary" aria-hidden="true" />
        <p className="text-sm text-muted-foreground">Confirmando seu e-mail…</p>
      </CardContent>
    </PageShell>
  );
}

function StatusIcon({ success }: { success: boolean }) {
  return success ? (
    <div className="mx-auto flex h-16 w-16 items-center justify-center rounded-full bg-income/10">
      <CheckCircle className="h-8 w-8 text-income" aria-hidden="true" />
    </div>
  ) : (
    <div className="mx-auto flex h-16 w-16 items-center justify-center rounded-full bg-warning/10">
      <MailWarning className="h-8 w-8 text-warning" aria-hidden="true" />
    </div>
  );
}

function ConfirmEmailContent() {
  const token = useSearchParams().get("token")?.trim() ?? "";
  const isHydrated = useAuthStore((s) => s.isHydrated);
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const emailConfirmed = useAuthStore((s) => s.user?.emailConfirmed);
  const confirm = useConfirmEmail();
  const resend = useResendEmailConfirmation();
  const { mutate: confirmEmail } = confirm;
  const startedRef = useRef(false);

  // Espera a sessão ser lida: logado, a confirmação atualiza o aviso do layout sem novo login.
  // A referência evita confirmar duas vezes (o mesmo token responderia "já confirmado").
  useEffect(() => {
    if (!token || !isHydrated || startedRef.current) return;
    startedRef.current = true;
    confirmEmail({ token });
  }, [token, isHydrated, confirmEmail]);

  const canResend = isAuthenticated && emailConfirmed === false;
  const renderHomeLink = (variant: "default" | "outline" = "default") =>
    isAuthenticated ? (
      <Link href="/" className={buttonVariants({ variant })}>
        Ir para o início
      </Link>
    ) : (
      <Link href="/login" className={buttonVariants({ variant })}>
        Entrar
      </Link>
    );

  if (token && (confirm.isIdle || confirm.isPending)) return <LoadingState />;

  if (confirm.isSuccess) {
    const alreadyConfirmed = confirm.data?.status === "AlreadyConfirmed";
    return (
      <PageShell>
        <CardHeader className="space-y-2">
          <StatusIcon success />
          <CardTitle className="text-xl">
            {alreadyConfirmed ? "Este e-mail já estava confirmado" : "E-mail confirmado"}
          </CardTitle>
          <CardDescription>
            {alreadyConfirmed
              ? "Não é preciso fazer mais nada."
              : "Tudo certo! Seu e-mail foi confirmado."}
          </CardDescription>
        </CardHeader>
        <CardFooter className="justify-center">{renderHomeLink()}</CardFooter>
      </PageShell>
    );
  }

  // Sem token no endereço, o link chegou incompleto
  const code = token ? getApiErrorCode(confirm.error) : "token_invalid";
  const isRateLimited =
    confirm.error instanceof ApiClientError && confirm.error.statusCode === 429;
  const content = isRateLimited ? RATE_LIMITED_CONTENT : getConfirmEmailErrorContent(code);
  // Erros do link não mudam numa nova tentativa; falha de rede ou do servidor, sim
  const canRetry = !!token && !isConfirmEmailLinkError(code);

  return (
    <PageShell>
      <CardHeader className="space-y-2">
        <StatusIcon success={false} />
        <CardTitle className="text-xl">{content.title}</CardTitle>
        <CardDescription>{content.description}</CardDescription>
      </CardHeader>
      <CardContent className="text-sm text-muted-foreground">
        {!isAuthenticated && (
          <p>Para pedir um novo link, entre na sua conta: o aviso no topo da página tem o botão de reenviar.</p>
        )}
        {isAuthenticated && emailConfirmed === true && <p>O e-mail da sua conta já está confirmado.</p>}
      </CardContent>
      <CardFooter className="flex-col gap-2 sm:flex-row sm:justify-center">
        {canRetry && (
          <Button
            type="button"
            variant="outline"
            onClick={() => confirmEmail({ token })}
            disabled={confirm.isPending}
          >
            Tentar novamente
          </Button>
        )}
        {canResend && (
          <Button type="button" onClick={() => resend.mutate()} disabled={resend.isPending}>
            {resend.isPending && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
            Enviar novo link
          </Button>
        )}
        {renderHomeLink(canResend ? "outline" : "default")}
      </CardFooter>
    </PageShell>
  );
}

export default function ConfirmEmailPage() {
  // useSearchParams exige um limite de Suspense para a rota poder ser pré-renderizada
  return (
    <Suspense fallback={<LoadingState />}>
      <ConfirmEmailContent />
    </Suspense>
  );
}
