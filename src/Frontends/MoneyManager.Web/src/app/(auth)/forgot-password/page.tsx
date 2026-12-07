"use client";

import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import Link from "next/link";
import { Loader2, MailCheck } from "lucide-react";
import { AuthBrandPanel } from "@/components/shared/auth-brand-panel";
import { FormErrorSummary } from "@/components/shared/form-error-summary";
import { useForgotPassword } from "@/hooks/use-auth";
import {
  AUTH_RATE_LIMIT_MESSAGE,
  FORGOT_PASSWORD_FALLBACK_MESSAGE,
  isRateLimitError,
} from "@/lib/password-reset";
import { forgotPasswordSchema, type ForgotPasswordFormData } from "@/lib/validators";

export default function ForgotPasswordPage() {
  const {
    register,
    handleSubmit,
    formState: { errors, submitCount },
  } = useForm<ForgotPasswordFormData>({
    resolver: zodResolver(forgotPasswordSchema),
  });

  const forgotPassword = useForgotPassword();
  const isRateLimited = isRateLimitError(forgotPassword.error);

  const onSubmit = (data: ForgotPasswordFormData) => {
    forgotPassword.mutate({ email: data.email });
  };

  return (
    <div className="login-page">
      <AuthBrandPanel />

      <div className="login-panel-right">
        <h2 className="login-title">Esqueci minha senha</h2>

        {forgotPassword.isSuccess ? (
          <>
            <p className="login-subtitle">Confira sua caixa de entrada.</p>

            {/* A mesma mensagem, exista a conta ou não */}
            <div className="login-notice login-notice-success" role="status">
              <MailCheck className="h-4 w-4" aria-hidden="true" />
              <div>
                <p>{forgotPassword.data?.message || FORGOT_PASSWORD_FALLBACK_MESSAGE}</p>
                <p className="mt-2">
                  O link vale por 1 hora. Se pedir de novo, use sempre o e-mail mais recente.
                </p>
              </div>
            </div>

            <Link href="/login" className="btn-login">
              Voltar para o login
            </Link>
            <button
              type="button"
              className="btn-login-secondary"
              onClick={() => forgotPassword.reset()}
            >
              Não recebeu? Pedir outro link
            </button>
          </>
        ) : (
          <>
            <p className="login-subtitle">
              Informe o e-mail da sua conta e enviaremos um link para você criar uma nova senha.
            </p>

            <form method="post" onSubmit={handleSubmit(onSubmit)} noValidate>
              <FormErrorSummary
                errors={errors}
                submitCount={submitCount}
                messages={isRateLimited ? [AUTH_RATE_LIMIT_MESSAGE] : undefined}
                apiError={isRateLimited ? undefined : forgotPassword.error}
                className="mb-4"
              />

              <div className="login-field">
                <label htmlFor="email">E-MAIL</label>
                <input
                  id="email"
                  type="email"
                  placeholder="seu@email.com"
                  autoComplete="email"
                  autoFocus
                  {...register("email")}
                />
                {errors.email && (
                  <p className="mt-1 text-sm text-destructive">{errors.email.message}</p>
                )}
              </div>

              <button type="submit" className="btn-login" disabled={forgotPassword.isPending}>
                {forgotPassword.isPending && (
                  <Loader2 className="mr-2 inline h-4 w-4 animate-spin" aria-hidden="true" />
                )}
                Enviar link
              </button>
            </form>

            <p className="login-register">
              Lembrou a senha? <Link href="/login">Entrar</Link>
            </p>
          </>
        )}
      </div>
    </div>
  );
}
