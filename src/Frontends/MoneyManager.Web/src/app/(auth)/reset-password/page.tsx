"use client";

import { Suspense } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { Loader2, MailWarning } from "lucide-react";
import { AuthBrandPanel } from "@/components/shared/auth-brand-panel";
import { FormErrorSummary } from "@/components/shared/form-error-summary";
import { useResetPassword } from "@/hooks/use-auth";
import {
  AUTH_RATE_LIMIT_MESSAGE,
  getResetPasswordLinkError,
  isRateLimitError,
  MISSING_TOKEN_LINK_ERROR,
  type ResetPasswordLinkErrorContent,
} from "@/lib/password-reset";
import { resetPasswordSchema, type ResetPasswordFormData } from "@/lib/validators";
import { useAuthStore } from "@/stores/auth-store";

function PageShell({ children }: { children: React.ReactNode }) {
  return (
    <div className="login-page">
      <AuthBrandPanel />
      <div className="login-panel-right">{children}</div>
    </div>
  );
}

/** Link vencido, usado, inválido ou de outro endereço: o caminho é pedir um novo. */
function LinkErrorState({ content }: { content: ResetPasswordLinkErrorContent }) {
  return (
    <PageShell>
      <h2 className="login-title">Criar nova senha</h2>
      <p className="login-subtitle">Não foi possível usar este link.</p>

      <div className="login-notice login-notice-warning" role="alert">
        <MailWarning className="h-4 w-4" aria-hidden="true" />
        <div>
          <p className="login-notice-title">{content.title}</p>
          <p>{content.description}</p>
        </div>
      </div>

      <Link href="/forgot-password" className="btn-login">
        Pedir novo link
      </Link>
      <Link href="/login" className="btn-login-secondary">
        Voltar para o login
      </Link>
    </PageShell>
  );
}

function ResetPasswordContent() {
  const token = useSearchParams().get("token")?.trim() ?? "";
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const {
    register,
    handleSubmit,
    formState: { errors, submitCount },
  } = useForm<ResetPasswordFormData>({
    resolver: zodResolver(resetPasswordSchema),
  });

  const resetPassword = useResetPassword();
  const linkError = getResetPasswordLinkError(resetPassword.error);
  const isRateLimited = isRateLimitError(resetPassword.error);
  // Depois do sucesso, o botão continua desabilitado até a navegação para o login
  const isBusy = resetPassword.isPending || resetPassword.isSuccess;

  if (!token) return <LinkErrorState content={MISSING_TOKEN_LINK_ERROR} />;
  if (linkError) return <LinkErrorState content={linkError} />;

  const onSubmit = (data: ResetPasswordFormData) => {
    resetPassword.mutate({ token, newPassword: data.newPassword });
  };

  return (
    <PageShell>
      <h2 className="login-title">Criar nova senha</h2>
      <p className="login-subtitle">
        Escolha uma senha nova para entrar na sua conta. Ela substitui a anterior.
      </p>

      {/* method="post": sem JS hidratado, o GET padrão levaria a senha para a URL */}
      <form method="post" onSubmit={handleSubmit(onSubmit)} noValidate>
        <FormErrorSummary
          errors={errors}
          submitCount={submitCount}
          messages={isRateLimited ? [AUTH_RATE_LIMIT_MESSAGE] : undefined}
          apiError={isRateLimited ? undefined : resetPassword.error}
          className="mb-4"
        />

        <div className="login-field">
          <label htmlFor="newPassword">NOVA SENHA</label>
          <input
            id="newPassword"
            type="password"
            placeholder="Mínimo 12 caracteres"
            autoComplete="new-password"
            autoFocus
            {...register("newPassword")}
          />
          {errors.newPassword ? (
            <p className="mt-1 text-sm text-destructive">{errors.newPassword.message}</p>
          ) : (
            <p className="mt-1 text-xs text-[#8B9AB0]">
              Pelo menos 12 caracteres, com uma letra maiúscula, um número e um caractere especial.
            </p>
          )}
        </div>

        <div className="login-field">
          <label htmlFor="confirmPassword">CONFIRMAR NOVA SENHA</label>
          <input
            id="confirmPassword"
            type="password"
            placeholder="Repita a nova senha"
            autoComplete="new-password"
            {...register("confirmPassword")}
          />
          {errors.confirmPassword && (
            <p className="mt-1 text-sm text-destructive">{errors.confirmPassword.message}</p>
          )}
        </div>

        {isAuthenticated && (
          <p className="mb-2 text-sm text-[#4A5568]">
            Há uma sessão aberta neste navegador. Ao salvar, ela será encerrada e você entra de novo
            com a nova senha.
          </p>
        )}

        <button type="submit" className="btn-login" disabled={isBusy}>
          {isBusy && <Loader2 className="mr-2 inline h-4 w-4 animate-spin" aria-hidden="true" />}
          Salvar nova senha
        </button>
      </form>

      <p className="login-register">
        Link vencido? <Link href="/forgot-password">Pedir novo link</Link>
      </p>
    </PageShell>
  );
}

export default function ResetPasswordPage() {
  // useSearchParams exige um limite de Suspense para a rota poder ser pré-renderizada
  return (
    <Suspense fallback={<PageShell>{null}</PageShell>}>
      <ResetPasswordContent />
    </Suspense>
  );
}
