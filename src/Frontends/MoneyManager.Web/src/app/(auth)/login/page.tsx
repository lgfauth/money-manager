"use client";

import { Suspense } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { CheckCircle, Loader2 } from "lucide-react";
import { loginSchema, type LoginFormData } from "@/lib/validators";
import { useLogin } from "@/hooks/use-auth";
import { AuthBrandPanel } from "@/components/shared/auth-brand-panel";
import { FormErrorSummary } from "@/components/shared/form-error-summary";
import { PASSWORD_RESET_SUCCESS_PARAM } from "@/lib/password-reset";

/** Aviso depois de criar a nova senha pelo link de recuperação. */
function PasswordResetNotice() {
  const hasResetPassword = useSearchParams().has(PASSWORD_RESET_SUCCESS_PARAM);
  if (!hasResetPassword) return null;

  return (
    <div className="login-notice login-notice-success" role="status">
      <CheckCircle className="h-4 w-4" aria-hidden="true" />
      <div>
        <p className="login-notice-title">Senha alterada</p>
        <p>Entre com a nova senha. Por segurança, os outros aparelhos conectados à conta vão precisar entrar de novo.</p>
      </div>
    </div>
  );
}

export default function LoginPage() {
  const {
    register,
    handleSubmit,
    formState: { errors, submitCount },
  } = useForm<LoginFormData>({
    resolver: zodResolver(loginSchema),
  });

  const loginMutation = useLogin();

  const onSubmit = (data: LoginFormData) => {
    loginMutation.mutate(data);
  };

  return (
    <div className="login-page">
      <AuthBrandPanel />

      {/* Painel direito — formulário */}
      <div className="login-panel-right">
        <h2 className="login-title">Bem-vindo</h2>
        <p className="login-subtitle">Entre com suas credenciais</p>

        {/* useSearchParams exige um limite de Suspense para a rota poder ser pré-renderizada */}
        <Suspense fallback={null}>
          <PasswordResetNotice />
        </Suspense>

        {/* method="post": sem JS hidratado, o GET padrão levaria a senha para a URL */}
        <form method="post" onSubmit={handleSubmit(onSubmit)}>
          <FormErrorSummary
            errors={errors}
            submitCount={submitCount}
            apiError={loginMutation.error}
            className="mb-4"
          />

          <div className="login-field">
            <label htmlFor="email">E-MAIL</label>
            <input
              id="email"
              type="email"
              placeholder="seu@email.com"
              autoComplete="email"
              {...register("email")}
            />
            {errors.email && (
              <p className="mt-1 text-sm text-destructive">{errors.email.message}</p>
            )}
          </div>

          <div className="login-field">
            <label htmlFor="password">SENHA</label>
            <input
              id="password"
              type="password"
              placeholder="••••••"
              autoComplete="current-password"
              {...register("password")}
            />
            {errors.password && (
              <p className="mt-1 text-sm text-destructive">
                {errors.password.message}
              </p>
            )}
          </div>

          <div className="login-forgot">
            <Link href="/forgot-password">Esqueci minha senha</Link>
          </div>

          <button
            type="submit"
            className="btn-login"
            disabled={loginMutation.isPending}
          >
            {loginMutation.isPending && (
              <Loader2 className="mr-2 inline h-4 w-4 animate-spin" />
            )}
            Entrar
          </button>
        </form>

        <p className="login-register">
          Não tem uma conta?{" "}
          <Link href="/register">Cadastre-se</Link>
        </p>
      </div>
    </div>
  );
}
