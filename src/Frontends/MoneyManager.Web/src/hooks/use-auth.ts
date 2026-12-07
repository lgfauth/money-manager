"use client";

import { useMutation } from "@tanstack/react-query";
import { useRouter } from "next/navigation";
import { apiClient } from "@/lib/api-client";
import { getApiErrorMessage } from "@/lib/api-errors";
import { useAuthStore } from "@/stores/auth-store";
import { queryClient } from "@/lib/query-client";
import { PASSWORD_RESET_SUCCESS_PARAM } from "@/lib/password-reset";
import type {
  ForgotPasswordRequestDto,
  ForgotPasswordResponseDto,
  LoginRequestDto,
  LoginResponseDto,
  RegisterRequestDto,
  ResetPasswordRequestDto,
} from "@/types/api";
import { toast } from "sonner";

function isLoginResponseDto(value: unknown): value is LoginResponseDto {
  if (!value || typeof value !== "object") {
    return false;
  }

  const candidate = value as Partial<LoginResponseDto>;
  return (
    typeof candidate.id === "string" &&
    typeof candidate.name === "string" &&
    typeof candidate.email === "string"
  );
}

export function useLogin() {
  const { login, hydrate, refreshUser } = useAuthStore();
  const router = useRouter();

  return useMutation({
    mutationFn: (data: LoginRequestDto) =>
      apiClient.post<LoginResponseDto | undefined>("/api/auth/login", data, {
        keepSessionOnUnauthorized: true,
      }),
    onSuccess: async (response) => {
      if (isLoginResponseDto(response)) {
        login({ id: response.id, name: response.name, email: response.email }, response.token);
        // A resposta do login não traz a situação da confirmação de e-mail: busca em segundo plano
        void refreshUser();
      } else {
        // Fallback para backend que autentica por cookie sem retornar o usuário no body.
        await hydrate();
      }

      if (!useAuthStore.getState().isAuthenticated) {
        throw new Error("Sessão não foi estabelecida após o login");
      }

      router.push("/");
    },
    onError: (error) => {
      toast.error(getApiErrorMessage(error, "E-mail ou senha inválidos"));
    },
  });
}

export function useRegister() {
  const { login, refreshUser } = useAuthStore();
  const router = useRouter();

  return useMutation({
    mutationFn: (data: RegisterRequestDto) =>
      apiClient.post<LoginResponseDto>("/api/auth/register", data),
    onSuccess: (response) => {
      login({ id: response.id, name: response.name, email: response.email }, response.token);
      // Conta nova: carrega o prazo de confirmação do e-mail para o aviso
      void refreshUser();
      router.push("/onboarding");
    },
    onError: (error) => {
      toast.error(getApiErrorMessage(error, "Erro ao criar conta"));
    },
  });
}

/**
 * Pede o link de recuperação de senha. A resposta é sempre a mesma, exista a conta ou não;
 * a página mostra o resultado (sem toast).
 */
export function useForgotPassword() {
  return useMutation({
    mutationFn: (data: ForgotPasswordRequestDto) =>
      apiClient.post<ForgotPasswordResponseDto>("/api/auth/forgot-password", data),
  });
}

/**
 * Define a nova senha pelo token do link e leva ao login com o aviso de sucesso. A API encerra as
 * sessões renováveis da conta; uma sessão aberta neste navegador também é encerrada, para o login
 * abrir (com sessão, o middleware levaria ao início) e a nova senha ser usada.
 */
export function useResetPassword() {
  const router = useRouter();

  return useMutation({
    mutationFn: (data: ResetPasswordRequestDto) =>
      apiClient.post<void>("/api/auth/reset-password", data),
    onSuccess: async () => {
      const { isAuthenticated, token, logout } = useAuthStore.getState();
      if (isAuthenticated) {
        await fetch(`${process.env.NEXT_PUBLIC_API_URL ?? ""}/api/auth/logout`, {
          method: "POST",
          credentials: "include",
          headers: token ? { Authorization: `Bearer ${token}` } : {},
        }).catch(() => {});
        logout();
        queryClient.clear();
      }

      router.replace(`/login?${PASSWORD_RESET_SUCCESS_PARAM}=1`);
    },
  });
}

export function useLogout() {
  const { logout } = useAuthStore();
  const router = useRouter();

  return async () => {
    await fetch(`${process.env.NEXT_PUBLIC_API_URL ?? ""}/api/auth/logout`, {
      method: "POST",
      credentials: "include",
    }).catch(() => {});
    logout();
    queryClient.clear();
    router.push("/login");
  };
}
