# Next.js Developer Guide — MoneyManager

## 1. Repository Overview

The monorepo contains two Next.js applications under `src/Frontends/`:

| Project | Path | Purpose | Next.js | React |
|---|---|---|---|---|
| **MoneyManager.Web** | `src/Frontends/MoneyManager.Web` | User-facing personal finance app (transactions, budgets, accounts, credit cards, reports, settings, PWA) | 16.4.6 | 19.1 |
| **MoneyManager.Backoffice** | `src/Frontends/MoneyManager.Backoffice` | Internal admin portal (job control, observability, audit, financial maintenance, legal documents, e-mail templates, premium, user usage, assistant dashboard and settings) | 16.4.6 | 19.2 |

### Key differences between the two apps

| | MoneyManager.Web | MoneyManager.Backoffice |
|---|---|---|
| Design system | shadcn/ui + Tailwind v4 | Plain CSS (no component library) |
| Data fetching | TanStack Query v5 via custom hooks | Raw `fetch` + `useEffect/useState` |
| State management | Zustand + TanStack Query | Local `useState` only |
| i18n | `next-intl` configured (pt-BR default), but UI strings are still hardcoded in pt-BR | None |
| Form handling | `react-hook-form` + Zod | Controlled inputs only |
| Auth mechanism | JWT in `sessionStorage` + httpOnly cookie | httpOnly cookie (server-side only) |
| Complexity | Full feature-rich app | Minimal operational tool |
| Charts | Recharts wrappers in `components/charts/` | Recharts only on the assistant Dashboard (`components/assistant/assistant-charts.tsx`) |

---

## 2. Architecture

### 2.1 Router Type and Folder Structure

Both apps use the **App Router** (Next.js 13+). There are no `pages/` directories.

#### MoneyManager.Web (`src/Frontends/MoneyManager.Web/src/`)

```
app/
  (auth)/           ← route group: public pages
    login/          ← "Esqueci minha senha" link; `?senha-redefinida=1` shows the success notice after a password reset
    register/
    account-deleted/
    confirm-email/  ← e-mail confirmation link (`?token=…`): confirms with or without a session and shows the result per error code
    forgot-password/ ← asks for the password reset link; always shows the same message (the API never reveals whether the account exists)
    reset-password/ ← password reset link (`?token=…`): new password with the registration rules, then `/login?senha-redefinida=1`; expired/used/invalid/other-address links offer a new link
    email-preferences/opt-out/ ← inactivity reminder opt-out link (`?token=…`, spec 014): opens with or without a session, disables the reminders with a `POST` sent by the page (a plain `GET` changes nothing, so mail link scanners don't opt out by accident), works again on reopening and shows the expired/invalid link messages with the path to Settings → E-mails; without `token` it shows the invalid link message without calling the API
  (dashboard)/      ← route group: protected pages (require authentication)
    layout.tsx      ← client-side auth guard + main shell (sidebar, header, e-mail confirmation banner, mobile-nav); removes the legacy push service worker
    template.tsx
    page.tsx        ← dashboard home
    transactions/
    accounts/       ← `/accounts` only redirects to Bancos e Contas; statement-imports/ holds the account statement import (spec 011: list of the 20 most recent, new = upload of OFX, PDF, images or `.xlsx` with `?accountId=`, [importId] = reading progress/failure, review/confirmation, result)
    bancos-e-contas/ ← unified accounts + credit cards list; the "Contas" section holds the statement import entry points ("Importar extrato", "Importações de extrato" and the "Importar extrato" button on each account item, shown disabled with the reason on accounts synced by Open Finance and hidden on Cash accounts); the "Cartões de Crédito" section holds the invoice import entry points ("Importar fatura", "Importações de fatura")
    bank-connections/
    budgets/
    categories/
    credit-cards/   ← cards, invoices and invoice-imports/ (invoice import — OFX read by the API on upload, PDF/images/`.xlsx` read by AI: list of the 20 most recent, new = upload, [importId] = tracking, review/confirmation, result)
    financial-health/
    reports/        ← financial reports (data from GET /api/reports/overview)
    report/         ← user feedback / bug report form
    settings/
    profile/
    recurring/
    onboarding/
  politica-de-privacidade/   ← legal pages (public)
  termos-de-uso/
  layout.tsx        ← root layout: fonts, next-intl provider, Providers wrapper
  globals.css
components/
  providers.tsx     ← TanStack Query, theme (next-themes), toaster (sonner) and auth hydration
  ui/               ← shadcn/ui primitives (button, dialog, input, etc.)
  layout/           ← sidebar, header, mobile-nav, whats-new-modal, email-confirmation-banner (fixed banner while `emailConfirmed === false`, with resend and days left), email-confirmation-required ("Confirme seu e-mail" screen shown by the dashboard layout instead of the whole shell after a `403 email_not_confirmed`: resend, "Já confirmei", correct the e-mail with the password, sign out; re-checks `/api/auth/me` when the tab becomes visible)
  shared/           ← reusable cross-feature components (page-header, empty-state, confirm-dialog, stat-card, auth-brand-panel — dark brand panel of the login, register and password recovery pages)
  charts/           ← Recharts wrappers (bar, line, area, pie/donut, tooltip)
  transactions/     ← feature-specific components
  accounts/         ← account-card (includes the "Importar extrato" action) and account-form
  bancos-e-contas/
  bank-connections/
  budgets/
  categories/       ← create-default-categories-button (categories page and invoice import review)
  credit-cards/
  invoice-imports/  ← AI invoice import (header indicator, transition watcher with toasts; upload: card picker, file picker with drag-and-drop/camera; status badge, processing steps, invoice summary/warnings, review: holders, items list, item editor sheet, totals/confirmation, result)
  statement-imports/ ← account statement import (header indicator, transition watcher with toasts; upload: account picker with synced accounts disabled, file picker with drag-and-drop/camera/thumbnails/image order; status badge, processing steps, statement summary/warnings, balance comparison, review: items in three groups — Novos, Possíveis duplicados, Já cadastrados (read-only, with the matching transaction) — item editor sheet with income/expense and categories filtered by type, totals/confirmation, result)
  dashboard/        ← dashboard blocks (data from /api/reports/overview + /api/dashboard/summary)
  financial-health/
  receipts/
  recurring/
  reports/
  lgpd/
  assistant/        ← financial assistant (spec 009): launcher button + side panel (Sheet), messages, tool tables, source link, LGPD consent, conversation list (open/rename/delete), 👍/👎 feedback, the confirmation card of a proposed category change (`assistant-action-card.tsx`) and the batch card of spec 010 (`assistant-batch-action-card.tsx`: one row per transaction with a checkbox, "Selecionar todas", "Confirmar selecionadas (N)", per-row result and summary after confirming)
config/
  constants.ts      ← app-wide constants (DEFAULT_PAGE_SIZE, DEFAULT_CURRENCY, COLOR_PRESETS)
  currencies.ts     ← supported currencies
  legal.ts          ← LGPD terms URLs and version
  navigation.ts     ← sidebar nav items
hooks/
  use-transactions.ts   ← TanStack Query hooks per domain
  use-accounts.ts
  use-auth.ts       ← login, register, logout, `useForgotPassword` (no toast; the page shows the API message) and `useResetPassword` (ends a session open in this browser, then goes to `/login?senha-redefinida=1`)
  use-email-confirmation.ts ← confirm by token (`useConfirmEmail`, no session needed) and resend the link (`useResendEmailConfirmation`, shows the wait time on `429`)
  use-email-preferences.ts ← inactivity reminder opt-out by the e-mail link token (`useInactivityReminderOptOut`, no session needed; refetches the settings on success)
  ...
i18n/
  config.ts         ← next-intl configuration (locale list, default locale)
  request.ts        ← server-side locale resolution for next-intl
lib/
  api-client.ts     ← fetch wrapper (fetchWithAuth, apiClient object); sendWithSessionRefresh/SessionUnauthorizedError and buildAuthenticatedRequest/expireSession for calls outside apiClient; `reportEmailConfirmationRequired` marks the e-mail confirmation block in the auth-store on `403 email_not_confirmed` (also called by the assistant stream and the receipt upload, which use `fetch` directly)
  session-refresh.ts ← session renewal via POST /api/auth/refresh (one call in flight per tab; refreshSession updates the auth-store token)
  assistant-stream.ts ← SSE reader for the assistant (fetch + ReadableStream, parseSseBlock)
  assistant-display.ts ← assistant table cell formatting, source label ("Baseado em N transações de outubro") and /transactions link, history → panel messages (toChatMessages), confirmation card status (pending past `expiresAt` shows as expired), conversation date and 👎 reasons
  api-errors.ts     ← ApiClientError class + error message extraction; `getApiErrorCode` reads the stable `code` of the `ApiErrorResponse` (e.g. `token_expired`)
  email-confirmation.ts ← days left until the confirmation deadline, the confirmation page texts per error code and `isEmailNotConfirmedResponse` (`403` with `code` `email_not_confirmed`)
  password-reset.ts ← password recovery texts: reset link errors per code, the `auth` rate-limit message (`429` without body) and the login success param
  dates.ts          ← date-only values from the API (format, date input value, local today) — no time-zone conversion
  legacy-service-worker-cleanup.ts ← temporary removal of the old push service worker (/sw.js)
  invoice-import.ts ← invoice import labels, route helper, active statuses, polling interval, date formatting, upload limits/messages and file classification (mirrors CreateInvoiceImportValidator: one OFX by the `.ofx` extension, one PDF, 1–10 images or one `.xlsx`, no mixing)
  statement-import.ts ← statement import routes, labels, upload limits/messages and file classification (mirrors CreateStatementImportValidator: one OFX, one PDF, 1–10 images or one `.xlsx`, no mixing; reuses the invoice classification for PDF/images/`.xlsx`), item warning texts, review groups and rules mirrored from the backend (93-day/future date, blocking warnings, draft state, confirm payload, `compareStatementBalance`) — guidance only, the API revalidates
  invoice-import-review.ts ← review rules mirrored from the backend (blocking warnings, 60-day/future date, card schedule tolerance, totals, confirm payload) — guidance only, the API revalidates. `documentComparisonTotal` picks the invoice total compared with the selected items: the printed totals of the chosen holders (`printedTotalAmount`), else the period total (`periodTotalAmount`), else the statement total
  money-privacy.ts  ← currency formatting / value masking helpers
  query-client.ts   ← QueryClient singleton + queryKeys registry
  user-display.ts   ← user name/avatar display helpers
  utils.ts          ← clsx/cn helpers
  validators.ts     ← Zod schemas (`newPasswordRules` mirrors the backend `PasswordRules`: registration, profile password change and password reset)
stores/
  auth-store.ts     ← Zustand auth state
  breadcrumb-store.ts
  invoice-import-draft-store.ts ← persisted (localStorage) review drafts of invoice imports
  statement-import-draft-store.ts ← persisted (localStorage) review drafts of statement imports
  money-privacy-store.ts
  settings-store.ts
  ui-store.ts
  assistant-store.ts ← assistant panel open state, view (chat/history) and current conversation (messages being streamed or reopened)
types/
  transaction.ts    ← TypeScript interfaces mirroring API DTOs
  account.ts
  ...
middleware.ts       ← Next.js middleware: cookie-based redirect for same-origin deploys
```

#### MoneyManager.Backoffice (`src/Frontends/MoneyManager.Backoffice/src/`)

```
app/
  (secure)/         ← route group: protected pages
    layout.tsx      ← server component: sidebar nav + logout button
    page.tsx        ← overview dashboard
    jobs/
    errors-latency/
    financial-maintenance/
    audit/
    documents/      ← list + documents/[slug] Markdown editor
    email-templates/ ← e-mail templates (spec 013): list (type, subject, default/edited, last change and author)
      [type]/       ← subject + Markdown editor with clickable placeholders, debounced server preview (HTML in a sandboxed iframe and plain text), save errors kept beside the form, test send; 403 shown as "Somente Admin"
    subscriptions/
    user-activity/  ← user usage (spec 012): summary cards, range filter, name/e-mail search, server pagination; users without presence shown as "Sem registro desde DD/MM/AAAA"; absence notice columns and "Aviso final enviado" range (spec 014); "Exclusão" column with the inactive-account deletion eligibility and its reason, plus a "Ver dados" modal that fetches the per-collection counts only when opened and holds the "Excluir conta" confirmation (typed e-mail + reason); the row shows the latest deletion request and the list refreshes every 10 s while one is in progress (spec 015)
    assistant/
      layout.tsx    ← Dashboard / Configurações tabs (no chart import here)
      page.tsx      ← assistant Dashboard: period filter (7/30/90 days or custom, Brasília dates), KPIs vs previous period, alerts, charts, per-tool table, latest 👎 with comment (links to the detail)
      conversations/ ← answer explorer: combinable filters, pagination, user id + masked e-mail, no content
        [id]/       ← answer detail with content (Operator; each opening is audited by the API; 403 explained to Viewer)
      settings/     ← assistant on/off, model, quota, cost cap and system prompt versions
  api/              ← Next.js API routes
    login/          ← sets the admin auth cookie
    logout/
    proxy/[...path] ← server-side proxy to the admin API
  login/
  layout.tsx        ← root layout (minimal: fonts only)
  globals.css
components/
  logout-button.tsx
  assistant/
    assistant-tabs.tsx   ← tabs of the assistant section: Dashboard, Conversas, Configurações (usePathname; subpages keep their tab active)
    assistant-charts.tsx ← Recharts charts of the Dashboard; the only Backoffice file that imports recharts
lib/
  admin-api.ts      ← fetch helpers for the admin API (request, postJson, putJson)
  admin-auth.ts     ← auth token helpers (httpOnly cookie, no JS access)
types/
  email-template.ts ← mirrors the DTOs of /api/admin/email-templates
  subscription.ts
  user-activity.ts  ← mirrors the DTOs of GET /api/admin/user-activity, GET .../{userId}/deletion-info and POST .../{userId}/inactive-deletion
```

### 2.2 Component Architecture

#### MoneyManager.Web

The split strategy is **feature-driven with explicit `"use client"` when needed**:

- **Server Components** (default): `layout.tsx` at the root level, static pages that do not require interactivity or auth state.
- **Client Components** (`"use client"`): Every page under `(dashboard)/` and nearly all feature components. The dashboard `layout.tsx` is a Client Component because it reads Zustand auth state and performs client-side routing.

The convention is: if a component uses `useState`, `useEffect`, any Zustand store, any TanStack Query hook, or browser-only APIs, add `"use client"` at the top of the file.

#### MoneyManager.Backoffice

All pages are Client Components (`"use client"`) because they use `useEffect` + `useState` for data fetching. The root `layout.tsx` is a Server Component (no client-side imports).

### 2.3 Data Flow

#### MoneyManager.Web

```
Page / Component → Domain hook → apiClient → Operational API
                                     ↑
                       session token and 401 handling
                       (renews the session once, then logs out)
```

1. The `apiClient` object (`lib/api-client.ts`) wraps `fetch` with auth headers and error normalization. Forms with passwords or API keys must declare `method="post"`: without hydrated JS, the default GET would put the secret in the URL.
2. Each domain has a dedicated hook file (`hooks/use-*.ts`) that calls `apiClient` through TanStack Query.
3. Pages and components import only the hook — they should not call `apiClient` directly. (Current exceptions to clean up: `(dashboard)/onboarding/page.tsx` and `(dashboard)/report/page.tsx`.)
4. **Session renewal on 401.** The access token lasts 1 hour; the httpOnly refresh cookie lasts 7
   days. Every call wrapped by `sendWithSessionRefresh(send, path)` (all `apiClient` methods, the
   assistant stream, the invoice/statement XHR uploads and the receipt analysis) works like this:
   `send` throws `SessionUnauthorizedError` on a session `401`; the wrapper calls
   `refreshSession()` (`lib/session-refresh.ts`) and runs `send` again **once**. `send` must read
   the token from the auth-store on each call, so the retry uses the new one. If the renewal is
   refused, or the retry gets `401` again, it falls back to `expireSession()` (logout + `/login`).
   Concurrent `401`s in the same tab share a single `/api/auth/refresh` call; if another request
   already changed the token meanwhile, the wrapper only retries. Rules:
   - the renewal uses a plain `fetch`, never `apiClient`, so a failed refresh cannot trigger
     another one; `/api/auth/login`, `/register`, `/refresh` and `/logout` never renew;
   - a `401` with a body under `keepSessionOnUnauthorized` (wrong password) is a normal error:
     no renewal, no logout; the JWT `401` has no body;
   - `hydrate()` renews when `/api/auth/me` answers `401` and asks `/me` again with the new
     token, so a new tab opened after the access token expired restores the session without the
     login screen;
   - two tabs renewing at the very same instant can race on the rotated refresh token: the tab
     that loses goes to `/login`, the other keeps the session.
5. **Streaming (SSE).** Responses read as they arrive cannot go through `apiClient`, which waits for
   a single JSON body. The assistant uses `lib/assistant-stream.ts`: a `fetch` POST with the same
   auth as `apiClient` (`buildAuthenticatedRequest`, `credentials: "include"`, wrapped by
   `sendWithSessionRefresh`; the question is only re-sent when the `401` arrives before the stream
   opens, which is always the case for an HTTP status), `response.body.getReader()` with a `TextDecoder({ stream: true })` buffer split on blank
   lines, and `parseSseBlock` for `event:`/`data:` lines. A non-OK status (refusals before the
   stream opens) becomes `ApiClientError`, like any API call. The hook (`useAssistantChat` in
   `hooks/use-assistant.ts`) owns the request (`AbortController`) and applies each event to the
   Zustand store (`assistant-store.ts`); components only read the store and call the hook. Server
   state that the stream changes (remaining quota) is updated with `queryClient.setQueryData`, and
   the conversation list (`useInfiniteQuery`) is invalidated at the end of each answer. Reopening a
   conversation fetches its history with `queryClient.fetchQuery` (`staleTime: 0`) and loads it into
   the store, so the chat keeps a single source for streamed and reopened messages. Mutations that
   change a message already in the store (confirming or cancelling a proposed change with
   `useConfirmAssistantAction`/`useCancelAssistantAction`, called with `{ actionId, transactionIds? }`;
   a batch sends `transactionIds` only when some rows were unselected) update it with
   `updateMessage`; a `404`/`409` answer is shown on the card itself instead of a toast.
   `AssistantMessageItem` picks the card by `action.type` (`Recategorize` or `RecategorizeBatch`),
   and actions coming from the stream or the history go through `normalizeAction` so `items` is
   always an array.

#### MoneyManager.Backoffice

In proxy mode, the request flow is:

```
Page component → admin-api.ts → /api/proxy → Admin API
                                    ↑
                           httpOnly cookie (server-side)
```

1. `lib/admin-api.ts` exports plain async functions (no hooks).
2. Pages call these functions directly inside `useEffect`.
3. If `NEXT_PUBLIC_ADMIN_API_URL` is unset or is the placeholder, the helpers call
   `/api/proxy`; the proxy, not the browser helper, reads the httpOnly cookie and
   forwards the token to the API.
4. A configured `NEXT_PUBLIC_ADMIN_API_URL` selects direct browser calls instead.
   `getAdminToken()` currently returns `null`, so these calls do not receive the
   proxy's Authorization header; protected API requests can return 401. The
   checked-in `railway.admin.toml` sets this build
   argument from `ADMIN_API_URL`; review this limitation when deploying. The login
   route still uses `ADMIN_API_URL` server-side.
5. `request` (GET), `postJson` and `putJson` throw `AdminApiError` (an `Error` with the HTTP
   `status`, same message as before) for non-OK responses other than 401, so a page can react to a
   specific status — e.g. the assistant message detail explains a 403 to Viewer and a 404, and the
   orphan user-data cleanup in `financial-maintenance` shows "Somente Admin pode executar a limpeza"
   on 403, `assistant/settings` tells read-only roles that only Admin can change the assistant, and
   the `user-activity` deletion detail shows "Usuário não encontrado" on 404 and turns a 403 on
   "Excluir conta" into "Somente Admin".
6. **Charts.** The Backoffice uses **recharts** only on the assistant Dashboard. Import it only from
   `components/assistant/assistant-charts.tsx`, which only `app/(secure)/assistant/page.tsx` uses,
   so the package stays out of the bundle of the other pages (do not import it in a layout). Other
   pages keep plain CSS cards and tables.

---

## 3. How to Build New Features

### 3.1 Adding a New Page

**MoneyManager.Web — protected page under `(dashboard)/`**:

**Step 1 — Create the route file**:

```
src/app/(dashboard)/my-feature/page.tsx
```

**Step 2 — Implement the page component**:

```tsx
// src/app/(dashboard)/my-feature/page.tsx
"use client";

import { PageHeader } from "@/components/shared/page-header";
import { useMyFeature } from "@/hooks/use-my-feature";

export default function MyFeaturePage() {
  const { data, isLoading } = useMyFeature();

  if (isLoading) {
    return <div className="flex h-32 items-center justify-center">
      <div className="h-6 w-6 animate-spin rounded-full border-4 border-primary border-t-transparent" />
    </div>;
  }

  return (
    <div>
      <PageHeader title="My Feature" />
      {/* content */}
    </div>
  );
}
```

**Step 3 — Add to navigation** in `src/config/navigation.ts` if the page should appear in the sidebar.

**For a page with metadata** (SEO / PWA), export `metadata` from a Server Component wrapper. Since most dashboard pages are Client Components, metadata is typically set only at the layout level — do not add `export const metadata` to a `"use client"` file (it will be silently ignored by Next.js).

### 3.2 Connecting to a BFF Endpoint

**Step 1 — Define the TypeScript types** in `src/types/`:

```typescript
// src/types/my-feature.ts
export interface MyFeatureRequestDto {
  name: string;
  amount: number;
}

export interface MyFeatureResponseDto {
  id: string;
  name: string;
  amount: number;
  createdAt: string;
}
```

**Step 2 — Add the query key** in `src/lib/query-client.ts`:

```typescript
export const queryKeys = {
  // ... existing keys
  myFeature: ["my-feature"] as const,
  myFeatureById: (id: string) => ["my-feature", id] as const,
};
```

**Step 3 — Create the hook file** in `src/hooks/`:

```typescript
// src/hooks/use-my-feature.ts
"use client";

import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { apiClient } from "@/lib/api-client";
import { getApiErrorMessage } from "@/lib/api-errors";
import { queryKeys } from "@/lib/query-client";
import type { MyFeatureRequestDto, MyFeatureResponseDto } from "@/types/my-feature";
import { toast } from "sonner";

export function useMyFeature() {
  return useQuery({
    queryKey: queryKeys.myFeature,
    queryFn: () => apiClient.get<MyFeatureResponseDto[]>("/api/my-feature"),
  });
}

export function useCreateMyFeature() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (data: MyFeatureRequestDto) =>
      apiClient.post<MyFeatureResponseDto>("/api/my-feature", data),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: queryKeys.myFeature });
      toast.success("Criado com sucesso");
    },
    onError: (error) =>
      toast.error(getApiErrorMessage(error, "Erro ao criar")),
  });
}
```

**Authentication** is handled automatically by `fetchWithAuth` in `api-client.ts` — the `Bearer` token is read from `useAuthStore.getState().token` and appended to every request. Do not add auth headers manually in hooks or components.

**Step 4 — Use in the page**:

```tsx
const { data, isLoading, error } = useMyFeature();
```

### 3.3 Adding a New Component

**Decision: Server vs Client Component**

- Does it use `useState`, `useEffect`, event handlers, or Zustand/TanStack Query? → `"use client"`
- Is it purely presentational with only props? → Server Component (no directive needed)

**File placement**:
- Reusable across features → `src/components/shared/`
- Feature-specific → `src/components/my-feature/`
- shadcn/ui primitive extension → `src/components/ui/`

**Example — new shared component**:

```tsx
// src/components/shared/amount-badge.tsx
import { cn } from "@/lib/utils";

interface AmountBadgeProps {
  amount: number;
  currency?: string;
  className?: string;
}

export function AmountBadge({ amount, currency = "BRL", className }: AmountBadgeProps) {
  const isPositive = amount >= 0;

  return (
    <span className={cn(
      "inline-flex items-center rounded-md px-2 py-1 text-sm font-medium",
      isPositive ? "bg-green-100 text-green-700" : "bg-red-100 text-red-700",
      className
    )}>
      {new Intl.NumberFormat("pt-BR", { style: "currency", currency }).format(amount)}
    </span>
  );
}
```

Props must always be typed with a `Props` interface (not inline or `React.FC`).

### 3.4 Adding a Form

Forms use **`react-hook-form` + Zod** validation. All schemas live in `src/lib/validators.ts`.

**Step 1 — Add the Zod schema** to `src/lib/validators.ts`:

```typescript
export const myFeatureSchema = z.object({
  name: z.string().min(1, "Nome obrigatório"),
  amount: z.number().positive("Valor deve ser positivo"),
});

export type MyFeatureFormData = z.infer<typeof myFeatureSchema>;
```

**Step 2 — Build the form component**:

```tsx
// src/components/my-feature/my-feature-form.tsx
"use client";

import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { myFeatureSchema, type MyFeatureFormData } from "@/lib/validators";
import { useCreateMyFeature } from "@/hooks/use-my-feature";
import { Button } from "@/components/ui/button";

interface MyFeatureFormProps {
  onSuccess?: () => void;
}

export function MyFeatureForm({ onSuccess }: MyFeatureFormProps) {
  const createMutation = useCreateMyFeature();

  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<MyFeatureFormData>({
    resolver: zodResolver(myFeatureSchema),
  });

  const onSubmit = (data: MyFeatureFormData) => {
    createMutation.mutate(data, { onSuccess });
  };

  return (
    <form onSubmit={handleSubmit(onSubmit)} className="space-y-4">
      <div>
        <label htmlFor="name">Nome</label>
        <input id="name" {...register("name")} />
        {errors.name && <p className="text-sm text-red-500">{errors.name.message}</p>}
      </div>
      <Button type="submit" disabled={createMutation.isPending}>
        {createMutation.isPending ? "Salvando..." : "Salvar"}
      </Button>
    </form>
  );
}
```

### 3.5 Adding a New Route with Parameters

**Dynamic segment** — create the folder with brackets:

```
src/app/(dashboard)/my-feature/[id]/page.tsx
```

**Put the query in the hook** from section 3.2:

```typescript
// Add to src/hooks/use-my-feature.ts
export function useMyFeatureById(id: string) {
  return useQuery({
    queryKey: queryKeys.myFeatureById(id),
    queryFn: () => apiClient.get<MyFeatureResponseDto>(`/api/my-feature/${id}`),
    enabled: !!id,
  });
}
```

**Read the parameter and call the hook**:

```tsx
// src/app/(dashboard)/my-feature/[id]/page.tsx
"use client";

import { useParams } from "next/navigation";
import { useMyFeatureById } from "@/hooks/use-my-feature";

export default function MyFeatureDetailPage() {
  const params = useParams<{ id: string }>();

  const { data, isLoading, error } = useMyFeatureById(params.id);

  if (isLoading) return <div>Carregando...</div>;
  if (error) return <div>Erro ao carregar.</div>;
  if (!data) return <div>Não encontrado</div>;

  return <div>{data.name}</div>;
}
```

### 3.6 Global State

The app uses **Zustand** for client-side global state and **TanStack Query** for server state.

- **Server state** (data that lives in the API) → always use TanStack Query hooks. Do not copy API data into Zustand.
- **Client-only state** (auth tokens, UI preferences, breadcrumbs, money privacy toggle) → Zustand stores.

**Adding a new Zustand store** (follow the pattern from `stores/ui-store.ts`):

```typescript
// src/stores/my-store.ts
import { create } from "zustand";

interface MyState {
  isOpen: boolean;
  setIsOpen: (value: boolean) => void;
}

export const useMyStore = create<MyState>((set) => ({
  isOpen: false,
  setIsOpen: (value) => set({ isOpen: value }),
}));
```

Existing stores:
- `auth-store.ts` — user (`CurrentUserDto`, including `emailConfirmed` and `emailConfirmationDeadline` from `/api/auth/me`), token, isAuthenticated, isHydrated; `login`, `logout`, `hydrate` (renews the session on `401`), `refreshUser` (re-reads `/api/auth/me` without touching the session or preferences — used after login/register, e-mail confirmation and e-mail change, since the login response has no confirmation status; a confirmed e-mail also clears the block), `emailConfirmationRequired`/`setEmailConfirmationRequired` (set by the api-client on `403 email_not_confirmed`, without logging out or renewing; cleared by login, logout, `hydrate`, a confirmed `refreshUser` and the e-mail correction on the block screen — the dashboard layout then invalidates all queries), `setSessionToken` (token swap after a renewal, without touching the user or preferences)
- `breadcrumb-store.ts` — page breadcrumb labels
- `invoice-import-draft-store.ts` — local draft of the invoice import review (selected holders, item selection and edits), per import, persisted in `localStorage` (`mm_invoice_import_drafts`) with zustand `persist`; see "Local drafts of server data" below
- `statement-import-draft-store.ts` — local draft of the statement import review (item selection and edits), per import and version, persisted in `localStorage` (`mm_statement_import_drafts`); same rules as the invoice drafts (cleared on confirm/discard, when the import leaves `AwaitingReview`, on logout and on another user's login)
- `money-privacy-store.ts` — whether monetary values are hidden
- `settings-store.ts` — persisted user display preferences (currency, locale)
- `ui-store.ts` — sidebar open/collapsed state
- `assistant-store.ts` — assistant panel open state, view (`chat`/`history`), current conversation id and its messages (client-side chat state, updated by the streaming events or loaded from a reopened conversation with `loadConversation`)

### 3.7 Adding a Protected Route

There are two layers of route protection:

**Layer 1 — `middleware.ts`** (edge, cookie-based, same-origin only). A protected route opens with either `mm_access_token` or `mm_refresh_token` (the client renews the session); public routes redirect to `/` only with `mm_access_token`, except those also listed in `PUBLIC_PATHS_WITH_SESSION` (`/account-deleted`, `/confirm-email`, `/email-preferences`, `/forgot-password`, `/reset-password`), which open with or without a session:

```typescript
// middleware.ts already handles cookie-based redirects for same-origin deploys.
// To add a new public path that should NOT redirect to login, add it to PUBLIC_PATHS:
const PUBLIC_PATHS = [
  "/login",
  "/register",
  "/forgot-password",
  "/reset-password",
  "/account-deleted",
  "/confirm-email",
  "/email-preferences",
  "/my-new-public-page",   // ← add here
];
```

**Layer 2 — `(dashboard)/layout.tsx`** (client-side, cross-origin fallback):

The layout already guards all routes under `(dashboard)/` via:

```typescript
useEffect(() => {
  if (isHydrated && !isAuthenticated) {
    router.replace(`/login?returnUrl=${encodeURIComponent(pathname)}`);
  }
}, [isHydrated, isAuthenticated, router, pathname]);
```

New protected pages placed inside the `(dashboard)/` route group are automatically protected by this guard. No additional code is needed.

---

## 4. Code Conventions

### 4.1 Naming Conventions

| Element | Convention | Example |
|---|---|---|
| Page files | `page.tsx` | `app/(dashboard)/transactions/page.tsx` |
| Layout files | `layout.tsx` | `app/(dashboard)/layout.tsx` |
| Component files | `kebab-case.tsx` | `transaction-table.tsx`, `confirm-dialog.tsx` |
| Hook files | `use-kebab-case.ts` | `use-transactions.ts` |
| Store files | `kebab-case-store.ts` | `auth-store.ts` |
| Type/interface files | `kebab-case.ts` | `transaction.ts` |
| Library/util files | `kebab-case.ts` | `api-client.ts`, `query-client.ts` |
| Config files | `kebab-case.ts` | `constants.ts`, `navigation.ts` |
| Component functions | PascalCase | `TransactionTable`, `ConfirmDialog` |
| Hook functions | `use` prefix + camelCase | `useTransactions`, `useCreateTransaction` |
| Type/interface names | PascalCase | `TransactionResponseDto`, `TransactionFilters` |
| Props interfaces | component name + `Props` | `TransactionTableProps` |
| Enum members | PascalCase | `TransactionType.Income` |

### 4.2 TypeScript Conventions

- **Strict mode** is enabled (`tsconfig.json`).
- Use `interface` for object shapes that may be extended (component props, API DTOs). Use `type` for unions, computed types, or Zod inferred types.
- API response types mirror the server DTOs. They are stored in `src/types/` and named `*RequestDto` / `*ResponseDto` to match the server naming convention.
- Avoid `any`. Prefer `unknown` when the type is genuinely unknown, then narrow with type guards.
- Zod schemas in `src/lib/validators.ts` are the source of truth for form types — derive the TypeScript type with `z.infer<typeof schema>`.
- The `apiClient` methods are generic: `apiClient.get<T>()`, `apiClient.post<T>()` etc. Always provide the return type parameter.

### 4.3 Styling Conventions

**MoneyManager.Web** uses **Tailwind CSS v4** with the following rules:

- Use the `cn()` utility from `src/lib/utils.ts` (combination of `clsx` + `tailwind-merge`) when class names are conditional:
  ```tsx
  import { cn } from "@/lib/utils";
  <div className={cn("base-classes", condition && "conditional-class", className)} />
  ```
- Prefer Tailwind utilities over custom CSS. Custom CSS is only in `globals.css` for base styles and login page layout.
- Color palette: primary brand color is `#00C896` (defined as `DEFAULT_COLOR` in `config/constants.ts`). Use the Tailwind `primary` token in components.
- Dark mode: managed by `next-themes`. Use `dark:` Tailwind variants for dark mode overrides.
- Responsive: mobile-first. Use `md:`, `lg:` prefixes for larger breakpoints. The sidebar is hidden on mobile; `MobileNav` appears instead.
- Do not use inline `style` attributes for layout; use Tailwind classes.

**MoneyManager.Backoffice** uses plain CSS classes defined in `globals.css`. There is no Tailwind.

### 4.4 Environment Variables

| Variable | Project | Description |
|---|---|---|
| `NEXT_PUBLIC_API_URL` | Web | Base URL of `MoneyManager.Api.Operational` (empty string = same origin) |
| `NEXT_PUBLIC_ADMIN_API_URL` | Backoffice | Selects direct browser calls when set; otherwise the client uses `/api/proxy` (also for the placeholder) |
| `ADMIN_API_URL` | Backoffice (server-only) | Target used by the login and `/api/proxy` routes to reach `MoneyManager.Api.Backoffice` |

**Rules**:
- Variables read on the client must have the `NEXT_PUBLIC_` prefix.
- Server-only secrets must NOT use the `NEXT_PUBLIC_` prefix.
- Default to empty string `""` or `process.env.NEXT_PUBLIC_API_URL ?? ""` — never hardcode URLs.
- Add new variables to `.env.example` (exists in `MoneyManager.Web`; the Backoffice frontend has none yet — create it when adding a variable there).
- `NEXT_PUBLIC_*` values are normally inlined at **build time**. For Web,
  `railway.web.toml` passes `API_URL` as `NEXT_PUBLIC_API_URL`; changing an already
  embedded value requires a rebuild. If the Web image was built with its default
  placeholder, its entrypoint can replace it in JavaScript files using runtime
  `API_URL` when the container starts.
- In `api-client.ts`, the base URL is read once at module load: `const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "";`

---

## 5. Good Practices Observed in This Codebase

- **Centralized API client**: All HTTP calls go through `lib/api-client.ts`. This is the single place where auth headers are attached and 401 handling (logout + redirect) is enforced. No component or hook ever calls `fetch` directly with a hardcoded URL.

- **Typed query keys**: `lib/query-client.ts` exports a `queryKeys` registry. All `useQuery` and `invalidateQueries` calls reference these constants, preventing cache key typos.

- **Summary invalidation**: the dashboard (`["dashboard", ...]` keys) and the reports page (`["reports", ...]`) aggregate transactions, accounts, credit cards, categories, budgets and recurring transactions. Every mutation on those entities must call `invalidateFinancialSummaries(qc)` from `lib/query-client.ts` — do not invalidate `["dashboard"]` by hand.

- **`ApiClientError` for structured error messages**: The custom error class carries `statusCode`, `messages[]`, and `data`. `getApiErrorMessage()` extracts the first useful message from the server's `ApiErrorResponse` structure for display in toasts.

- **TanStack Query for all server state**: Fetched data is never stored in `useState`. The hooks in `src/hooks/` own the data lifecycle — loading, error, stale, and invalidation.

- **Zod schemas as the single source of form types**: The schema in `validators.ts` defines validation rules; `z.infer<typeof schema>` produces the TypeScript type. There is no duplication between the schema and the form type.

- **Toast feedback on mutations**: Every `useMutation` has `onSuccess` and `onError` handlers that call `toast.success()` / `toast.error()`. User feedback is never left to the component that calls the mutation.

- **Middleware + layout guard dual protection**: Same-origin deploys get fast edge-level redirect from `middleware.ts`. Cross-origin deploys (e.g., API on a different Railway domain) fall back gracefully to the client-side layout guard.

- **Auth hydration on app start**: `Providers.tsx` calls `useAuthStore.getState().hydrate()` via `useEffect` once on mount. This hits `/api/auth/me` to verify the cookie and populate the Zustand store; on `401` it renews the session through the refresh cookie and asks `/me` again. Components wait for `isHydrated` before checking `isAuthenticated`.

- **Money privacy toggle**: `money-privacy-store.ts` + `use-money-privacy.ts` allow users to hide all monetary values across the app. Components read from this store rather than implementing their own hide/show logic.

- **Conditional polling for background jobs**: `use-invoice-imports.ts` polls an import only while it is active (`Queued`, `Processing`, `Confirming`) through a `refetchInterval` function that returns `false` in final states; the interval pauses with the tab hidden (TanStack Query default) and the query refetches on window focus. Follow this pattern for any job processed by the Worker — never poll unconditionally. The list (`useRecentInvoiceImports`, shared by the list page, the header indicator `InvoiceImportIndicator` and the toast watcher `InvoiceImportWatcher` rendered in the dashboard layout) polls every 10 s only while some job is active; with none, it queries only on load and on window focus. Statement imports follow the same pattern with their own pair: `useStatementImport`/`useRecentStatementImports` (`use-statement-imports.ts`), `StatementImportIndicator` next to the invoice indicator in the header and `StatementImportWatcher` in the dashboard layout; each indicator renders only while it has imports in progress or awaiting review.

- **Background job notifications**: `InvoiceImportWatcher` compares each list response with the previous one and shows a `sonner` toast when an import goes from active to `AwaitingReview` or `Failed`. The first response after loading the page only records the statuses (nothing is notified again after a reload), and the toast is skipped when the user is on that import's page or the import detail cache already shows the new status. `StatementImportWatcher` does the same for statement imports, but only for jobs leaving `Queued`/`Processing` (AI reading of PDF, images and `.xlsx`); OFX imports are read during the upload and arrive ready, so they never trigger a toast.

- **Multipart upload with progress**: `useCreateInvoiceImport` (`use-invoice-imports.ts`) sends the invoice files with `XMLHttpRequest` instead of `apiClient.postForm`, because `fetch` does not report upload progress. It sends the same Bearer token and cookie as `apiClient`, rejects `401` with `SessionUnauthorizedError` and is wrapped by `sendWithSessionRefresh` (renew and re-send once, progress back to 0), and exposes `progress` (0–100). Upload limits and messages mirror `CreateInvoiceImportValidator` in `lib/invoice-import.ts` (`validateInvoiceImportFiles`), so invalid batches are refused without calling the API; files without a browser-reported type get it from the extension before sending. On errors the page keeps the chosen files.

- **No service worker / no push**: the Web has no service worker and no browser (Web Push) notifications — users are notified only inside the app (header indicator and toasts). `lib/legacy-service-worker-cleanup.ts`, called once by the dashboard layout, unregisters the old `/sw.js` and its push subscription in browsers that installed it before it was removed (spec 004); it is temporary and can be deleted in a future version. Do not add a service worker for notifications.

- **Derived server lists need explicit invalidation**: `useInvoiceImportEligibleCards` (`GET /api/credit-card-invoice-imports/eligible-cards`) depends on the user's cards and on which ones are synced by Open Finance, but lives under its own key (`queryKeys.invoiceImportEligibleCards`). Every mutation that changes either — create/update/delete card (`use-credit-cards.ts`) and complete onboarding, sync, disconnect or unlink (`use-bank-connections.ts`) — invalidates it too; with the default `staleTime` (5 min) and `refetchOnWindowFocus: false`, a missed invalidation leaves the UI stale until logout. The same applies to `useStatementImportAccounts` (`GET /api/account-statement-imports/accounts`, `queryKeys.statementImportAccounts`): create/update/delete account (`use-accounts.ts`) and the same bank connection mutations invalidate it, and confirming a statement import (`useConfirmStatementImport`) invalidates accounts, transactions, the eligible accounts and the dashboard. When adding a query derived from other entities, add its key to the mutations of those entities.

- **Local drafts of server data**: the invoice import review keeps the user's unsaved work in `invoice-import-draft-store.ts`, never the server data itself (that stays in TanStack Query). A draft stores the import `version`; `InvoiceImportReview` restores it only when the version still matches (`restoreReviewState` in `lib/invoice-import-review.ts`) and otherwise discards it with a warning. It saves only when the state differs from the server's (`isSameReviewState`) and offers "Desfazer alterações". Drafts hold invoice descriptions and amounts, so they are cleared on confirm/discard (mutation `onSuccess`), when the import leaves `AwaitingReview` or returns `404`, on `logout()` and when another user logs in on the same browser (`ensureOwner`); drafts untouched for 30 days are dropped.

- **`useSearchParams` needs `<Suspense>`**: a client page that reads query parameters (e.g. `credit-cards/invoice-imports/new?cardId=`) wraps the component that calls `useSearchParams` in `<Suspense>`; otherwise the production build fails while prerendering the route.

- **Mirrored business rules are guidance only**: `lib/invoice-import-review.ts` repeats backend rules (item warnings, card closing/due tolerance) so the review can explain and block early, but the confirmation is always revalidated by the API. Keep these rules in that single file and update them together with the backend. For error lists, read `message` and `errors` from the `ApiErrorResponse` (`error.data`) with `readInvoiceImportApiError` (`lib/invoice-import.ts`) — `getApiErrorMessages` also collects `traceId`, `path` and the timestamp.

- **Date-only values from the API**: dates without time (transaction and purchase dates, invoice closing/due/payment dates, next occurrence) arrive as UTC midnight (e.g. `2026-10-22T00:00:00Z`). Always go through `lib/dates.ts`: `formatDateOnly(value)` / `formatDateOnly(value, { short: true })` for display (`dd/MM/aaaa` / `dd/MM`), `toDateInputValue(value)` to fill an `<input type="date">` and `todayDateInputValue()` for "today" in the local calendar. They read the `yyyy-MM-dd` part of the string, with no time-zone conversion. Never use `new Date(iso)` + `format`/`Intl` for these values — in Brazilian time it shows (and, in edit forms, saves) the previous day — nor `new Date().toISOString().slice(0, 10)` for today, which is already tomorrow after 21:00 in Brasília. Instants with a real time (`lastSyncAt`, `createdAt` of an import, terms `lastUpdatedAt`) keep using `new Date(iso)` in the browser time zone (`formatDateTime` in `lib/invoice-import.ts`).

- **Centralized constants**: `src/config/constants.ts` holds `DEFAULT_PAGE_SIZE`, `DEFAULT_CURRENCY`, color presets, and threshold percentages. No magic numbers are scattered through the codebase.

---

## 6. What NOT to Do

### Making API calls directly in components

```tsx
// WRONG — raw fetch inside a component
export function TransactionList() {
  const [data, setData] = useState([]);
  useEffect(() => {
    fetch("https://api.moneymanager.app/api/transactions")
      .then(r => r.json())
      .then(setData);
  }, []);
}

// CORRECT — use the hook
export function TransactionList() {
  const { data } = useTransactions(filters);
}
```

### Calling `apiClient` directly in a component or page

```tsx
// WRONG — component calls apiClient directly
export function BudgetCard() {
  useEffect(() => {
    apiClient.get<BudgetResponseDto[]>("/api/budgets").then(setData);
  }, []);
}

// CORRECT — call apiClient only inside a hook in src/hooks/
export function useBudgets() {
  return useQuery({
    queryKey: queryKeys.budgets(month),
    queryFn: () => apiClient.get<BudgetResponseDto[]>("/api/budgets"),
  });
}
```

### Unnecessary `"use client"` on server components

```tsx
// WRONG — forces client bundle for a purely static page
"use client";
export default function TermsPage() {
  return <main><h1>Termos de Uso</h1>...</main>;
}

// CORRECT — no directive; it's a Server Component
export default function TermsPage() {
  return <main><h1>Termos de Uso</h1>...</main>;
}
```

### Storing server state in Zustand

```typescript
// WRONG — duplicating TanStack Query state in a Zustand store
const useTransactionStore = create((set) => ({
  transactions: [],
  setTransactions: (txs) => set({ transactions: txs }),
}));

// CORRECT — TanStack Query owns all server data
const { data: transactions } = useTransactions(filters);
```

### Hardcoding the API base URL

```typescript
// WRONG
const res = await fetch("https://api.moneymanager.app/api/transactions");

// CORRECT
const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "";
const res = await fetch(`${API_URL}/api/transactions`);
// Or use apiClient which already reads NEXT_PUBLIC_API_URL
```

### Missing loading and error states

```tsx
// WRONG — no loading or error handling
export default function AccountsPage() {
  const { data } = useAccounts();
  return <ul>{data?.map(a => <li key={a.id}>{a.name}</li>)}</ul>;
}

// CORRECT
export default function AccountsPage() {
  const { data, isLoading, error } = useAccounts();

  if (isLoading) return <TableSkeleton />;
  if (error) return <p>Erro ao carregar contas.</p>;
  if (!data?.length) return <EmptyState message="Nenhuma conta cadastrada" />;

  return <ul>{data.map(a => <li key={a.id}>{a.name}</li>)}</ul>;
}
```

### Accessing `useAuthStore` in Server Components

```typescript
// WRONG — Zustand is client-only; this crashes in a Server Component
import { useAuthStore } from "@/stores/auth-store";
export default function Layout() {
  const { isAuthenticated } = useAuthStore(); // ReferenceError: window is not defined
}

// CORRECT — place any component that uses Zustand inside a Client Component (add "use client")
```

---

## 7. Next.js Version Notes

### MoneyManager.Web — Next.js 16 (16.4.6)

Features in active use:
- **App Router** with route groups `(auth)` and `(dashboard)`
- **`next-intl` v4** configured via `createNextIntlPlugin` in `next.config.ts` (locales `pt-BR`, `en-US`, `es-ES`, `fr-FR`; default `pt-BR`). No component uses `useTranslations` yet — strings are hardcoded in pt-BR
- **`next/font`** with `Sora` and `DM_Sans` (loaded via `next/font/google` with subset optimization)
- **`next/image`** configured to allow all `https` hostnames (for remote user profile pictures)
- **Turbopack** (`next dev --turbopack`, `next build --turbopack`) — the default dev/build bundler
- **`output: "standalone"`** — builds a self-contained server bundle for Docker/Railway deployment
- **PWA metadata** — `manifest.json`, `appleWebApp`, `viewport.themeColor` in root layout
- **`nuqs`** is installed but not used — URL filter/pagination state is read with `useSearchParams` from `next/navigation` (e.g. the transactions page)

Deprecated patterns to avoid:
- Do not use `getServerSideProps` or `getStaticProps` — these are Pages Router APIs
- Do not use `next/head` — use the `metadata` export from Server Components instead
- Do not use `next/router` — use `next/navigation` (`useRouter`, `usePathname`, `useSearchParams`)

### MoneyManager.Backoffice — Next.js 16 (16.4.6)

Both frontends use Next.js 16. Features in use:
- **App Router** with route group `(secure)`
- **`output: "standalone"`** for containerized deployment
- **Next.js API routes** in `app/api/` used as a server-side proxy (injects admin auth cookie into requests forwarded to `MoneyManager.Api.Backoffice`)

Deprecated patterns to avoid:
- Same as Web: no Pages Router APIs
- The admin API client (`lib/admin-api.ts`) explicitly checks for a placeholder string in `NEXT_PUBLIC_ADMIN_API_URL` and falls back to `/api/proxy`. Do not remove this check.
