"use client";

import { Suspense, useEffect, useRef } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { BellOff, Loader2, MailWarning } from "lucide-react";
import { Button, buttonVariants } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { useInactivityReminderOptOut } from "@/hooks/use-email-preferences";
import { ApiClientError, getApiErrorCode } from "@/lib/api-errors";
import { useAuthStore } from "@/stores/auth-store";

interface OptOutErrorContent {
  title: string;
  description: string;
}

// Mensagens por código de erro da API (`UserTokenException`); repetir não muda o resultado
const LINK_ERRORS: Record<string, OptOutErrorContent> = {
  token_expired: {
    title: "Este link expirou",
    description: "Os links para desativar os lembretes valem por 90 dias.",
  },
  token_invalid: {
    title: "Link inválido",
    description: "O link está incompleto ou não é mais válido.",
  },
};

const RATE_LIMITED_CONTENT: OptOutErrorContent = {
  title: "Muitas tentativas seguidas",
  description: "Aguarde um minuto e tente novamente.",
};

const GENERIC_ERROR: OptOutErrorContent = {
  title: "Não foi possível desativar agora",
  description: "Verifique sua conexão e tente novamente em instantes.",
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
        <p className="text-sm text-muted-foreground">Desativando os lembretes…</p>
      </CardContent>
    </PageShell>
  );
}

function StatusIcon({ success }: { success: boolean }) {
  return success ? (
    <div className="mx-auto flex h-16 w-16 items-center justify-center rounded-full bg-income/10">
      <BellOff className="h-8 w-8 text-income" aria-hidden="true" />
    </div>
  ) : (
    <div className="mx-auto flex h-16 w-16 items-center justify-center rounded-full bg-warning/10">
      <MailWarning className="h-8 w-8 text-warning" aria-hidden="true" />
    </div>
  );
}

function OptOutContent() {
  const token = useSearchParams().get("token")?.trim() ?? "";
  const isHydrated = useAuthStore((s) => s.isHydrated);
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const optOut = useInactivityReminderOptOut();
  const { mutate: optOutByToken } = optOut;
  const startedRef = useRef(false);

  // A desativação acontece pelo POST feito aqui no navegador: abrir o endereço (GET) não altera
  // nada, então os verificadores de link dos provedores de e-mail não desativam por acidente.
  // Espera a sessão ser lida, para os botões já saírem certos (com ou sem login). Chamar antes
  // disso, na montagem, faria a resposta se perder na remontagem do modo estrito do React. A
  // referência evita a chamada em dobro.
  useEffect(() => {
    if (!token || !isHydrated || startedRef.current) return;
    startedRef.current = true;
    optOutByToken({ token });
  }, [token, isHydrated, optOutByToken]);

  // Com sessão, leva direto às configurações; sem ela, a página de login
  const settingsLink =
    isAuthenticated ? (
      <Link href="/settings" className={buttonVariants()}>
        Abrir configurações
      </Link>
    ) : (
      <Link href="/login" className={buttonVariants()}>
        Entrar
      </Link>
    );
  const settingsPath = isAuthenticated
    ? "no cartão E-mails das Configurações"
    : "depois de entrar, no cartão E-mails das Configurações";

  // Sem token, espera só a sessão, para mostrar o botão certo
  if (!isHydrated || (token && (optOut.isIdle || optOut.isPending))) return <LoadingState />;

  if (optOut.isSuccess) {
    return (
      <PageShell>
        <CardHeader className="space-y-2">
          <StatusIcon success />
          <CardTitle className="text-xl">Lembretes desativados</CardTitle>
          <CardDescription>Você não receberá mais lembretes de ausência.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-2 text-sm text-muted-foreground">
          <p>Se mudar de ideia, é possível reativá-los {settingsPath}.</p>
          <p>
            O aviso de que a conta pode ser excluída por inatividade continua sendo enviado, para
            que você não perca seus dados sem saber.
          </p>
        </CardContent>
        <CardFooter className="justify-center">{settingsLink}</CardFooter>
      </PageShell>
    );
  }

  // Sem token no endereço, o link chegou incompleto e a API não é chamada
  const code = token ? getApiErrorCode(optOut.error) : "token_invalid";
  const isRateLimited =
    optOut.error instanceof ApiClientError && optOut.error.statusCode === 429;
  const isLinkError = !!code && code in LINK_ERRORS;
  const content = isRateLimited
    ? RATE_LIMITED_CONTENT
    : (isLinkError && code ? LINK_ERRORS[code] : GENERIC_ERROR);
  // Erros do link não mudam numa nova tentativa; falha de rede, do servidor ou o limite, sim
  const canRetry = !!token && !isLinkError;

  return (
    <PageShell>
      <CardHeader className="space-y-2">
        <StatusIcon success={false} />
        <CardTitle className="text-xl">{content.title}</CardTitle>
        <CardDescription>{content.description}</CardDescription>
      </CardHeader>
      <CardContent className="text-sm text-muted-foreground">
        <p>Você também pode desativar os lembretes {settingsPath}.</p>
      </CardContent>
      <CardFooter className="flex-col gap-2 sm:flex-row sm:justify-center">
        {canRetry && (
          <Button
            type="button"
            variant="outline"
            onClick={() => optOutByToken({ token })}
            disabled={optOut.isPending}
          >
            Tentar novamente
          </Button>
        )}
        {settingsLink}
      </CardFooter>
    </PageShell>
  );
}

export default function InactivityReminderOptOutPage() {
  // useSearchParams exige um limite de Suspense para a rota poder ser pré-renderizada
  return (
    <Suspense fallback={<LoadingState />}>
      <OptOutContent />
    </Suspense>
  );
}
