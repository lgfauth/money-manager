import { NextResponse } from "next/server";
import type { NextRequest } from "next/server";

// Rotas públicas que não requerem autenticação
const PUBLIC_PATHS = [
  "/login",
  "/register",
  "/forgot-password",
  "/reset-password",
  "/account-deleted",
  "/confirm-email",
  "/email-preferences",
];

// Rotas públicas que também abrem com sessão (as demais levam o usuário logado ao início).
// A recuperação de senha continua possível com uma sessão aberta no navegador.
const PUBLIC_PATHS_WITH_SESSION = [
  "/account-deleted",
  "/confirm-email",
  "/email-preferences",
  "/forgot-password",
  "/reset-password",
];

export function middleware(request: NextRequest) {
  const { pathname } = request.nextUrl;

  // Ignorar rotas estáticas e de API do Next.js
  if (
    pathname.startsWith("/_next") ||
    pathname.startsWith("/api/") ||
    pathname.startsWith("/favicon") ||
    pathname.includes(".")
  ) {
    return NextResponse.next();
  }

  const isPublicPath = PUBLIC_PATHS.some((p) => pathname.startsWith(p));

  // Se a API estiver em outro domínio, o cookie HttpOnly de auth pode não
  // existir no domínio do frontend. Nesse cenário, o middleware não consegue
  // decidir autenticação com confiabilidade e deve delegar para o guard client-side.
  const apiUrl = process.env.NEXT_PUBLIC_API_URL;
  let canTrustCookieInMiddleware = true;
  if (apiUrl) {
    try {
      const apiOrigin = new URL(apiUrl, request.url).origin;
      canTrustCookieInMiddleware = apiOrigin === request.nextUrl.origin;
    } catch {
      canTrustCookieInMiddleware = true;
    }
  }

  if (!canTrustCookieInMiddleware) {
    return NextResponse.next();
  }

  const hasToken = !!request.cookies.get("mm_access_token")?.value;
  // O cookie de acesso vence em 1 hora; com o de renovação, a página abre e o cliente renova a sessão
  const canRefresh = !!request.cookies.get("mm_refresh_token")?.value;

  // Redireciona para login se não autenticado em rota protegida
  if (!isPublicPath && !hasToken && !canRefresh) {
    const loginUrl = new URL("/login", request.url);
    loginUrl.searchParams.set("returnUrl", pathname);
    return NextResponse.redirect(loginUrl);
  }

  // Redireciona para dashboard se já autenticado tentando acessar rota pública
  const isOpenWithSession = PUBLIC_PATHS_WITH_SESSION.some((p) => pathname.startsWith(p));
  if (isPublicPath && hasToken && !isOpenWithSession) {
    return NextResponse.redirect(new URL("/", request.url));
  }

  return NextResponse.next();
}

export const config = {
  matcher: ["/((?!_next/static|_next/image|favicon.ico).*)"],
};
