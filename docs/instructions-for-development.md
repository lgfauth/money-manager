# MoneyManager — Instruções para Desenvolvimento

> Documento de referência técnica para desenvolvimento no monorepo **MoneyManager**.
> Reúne visão geral dos projetos, tecnologias, arquitetura, stack, modelo de
> desenvolvimento, boas práticas e a descrição de como cada aplicação funciona e
> foi construída.
>
> Repositório: `lgfauth/money-manager` · Sistema de gerenciamento financeiro pessoal.

---

## Índice rápido

- [Visão geral e arquitetura](#1-visão-geral)
- [Setup e execução local](PROJECT_SETUP.md)
- [Desenvolvimento backend (.NET)](DOTNET-GUIDE.md)
- [Desenvolvimento frontend (Next.js)](NEXTJS-GUIDE.md)
- [Deploy no Railway](RAILWAY_QUICK_START.md)
- [Fluxo SDD e aprovação por tarefa](SPEC-MONEY.md)
- [Comandos Git](GIT_COMMANDS.md) e [regras para agentes](../AGENTS.md)

## Sumário

- [1. Visão geral](#1-visão-geral)
- [2. Stack e tecnologias](#2-stack-e-tecnologias)
- [3. Arquitetura](#3-arquitetura)
- [4. Aplicações do monorepo](#4-aplicações-do-monorepo)
- [5. Bibliotecas de suporte](#5-bibliotecas-de-suporte)
- [6. Modelo de dados (domínio)](#6-modelo-de-dados-domínio)
- [7. Modelo de desenvolvimento e boas práticas](#7-modelo-de-desenvolvimento-e-boas-práticas)
- [8. Testes](#8-testes)
- [9. Build, execução e deploy](#9-build-execução-e-deploy)
- [10. Integrações externas](#10-integrações-externas)
- [11. Estrutura de pastas](#11-estrutura-de-pastas)

---

## 1. Visão geral

O MoneyManager é um sistema de finanças pessoais organizado como **monorepo** com
múltiplas aplicações independentes que compartilham as mesmas camadas de suporte:

| Aplicação | Tipo | Runtime / Stack | Porta padrão |
|---|---|---|---|
| **API Operacional** | Web API REST | .NET 10 / ASP.NET Core | 5000 |
| **API de Backoffice** | Web API REST (interna) | .NET 10 / ASP.NET Core | 5243 |
| **Worker Operacional** | Background Service | .NET 10 Worker Service | — (sem HTTP) |
| **Frontend Web** | SPA/SSR | Next.js 16 · React 19 · TS | 3000 |
| **Portal de Administração** | SPA/SSR | Next.js 16 · React 19 · TS | 3010 |

As três aplicações .NET (2 APIs + Worker) reutilizam as bibliotecas **Domain**,
**Application**, **Infrastructure** e **Observability**. Os dois frontends são
projetos Next.js independentes, cada um consumindo apenas a sua respectiva API.

> **Nota de versão:** os arquivos `*.csproj` têm como alvo **`net10.0`** (fonte
> de verdade). Alguns pacotes `Microsoft.*` ainda estão na linha 9.0.x —
> considere sempre o `TargetFramework` do `.csproj` como oficial.

---

## 2. Stack e tecnologias

### Backend (.NET)

| Item | Escolha |
|---|---|
| Runtime / linguagem | .NET 10 / C# (recursos estáveis mais recentes) |
| Web framework | ASP.NET Core Web API |
| Banco de dados | MongoDB (driver oficial `MongoDB.Driver` 3.14 — **sem EF Core**) |
| Autenticação | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer`) |
| Hash de senha | `BCrypt.Net-Next` |
| Validação | **FluentValidation** (validators registrados por assembly scan e invocados explicitamente nos controllers; nunca dentro dos services) |
| Logging | NLog via `ILogger<T>` (`NLog.Web.AspNetCore`) |
| Documentação de API | Swashbuckle 6.9 (Swagger) — habilitado apenas em `Development` |
| Cache | `Microsoft.Extensions.Caching.Memory` |
| Markdown (backoffice) | `Markdig` |
| IA (Anthropic) | SDK oficial `Anthropic` 13.8 (no `MoneyManager.Infrastructure`; API versão `2026-10-21`). Cliente registrado em um só ponto, `AddAnthropicClient` (`Services/AI/AnthropicServiceCollectionExtensions.cs`), usado pela API Operacional (100 s) e pelo Worker (10 min), sobre o `HttpClient` nomeado `"anthropic"` do `IHttpClientFactory`, com a chave de `Anthropic:ApiKey` e sem novas tentativas automáticas. Exceção: o assistente financeiro usa um cliente próprio (`AddAnthropicAssistantLlmClient`, `HttpClient` `"anthropic-assistant"`) com `Assistant:MaxRetries` novas tentativas em 429/5xx e tempo limite `Assistant:TimeoutSeconds` |
| Imagens (importação de fatura) | `SkiaSharp` + `SkiaSharp.NativeAssets.Linux.NoDependencies` 3.119 (no `MoneyManager.Infrastructure`; a biblioteca nativa de Linux vem no pacote, sem pacotes de sistema no Docker) |
| Nullable / ImplicitUsings | Habilitados em todos os projetos |

### Frontend (Next.js)

**Web (usuário final)** — Next.js 16.4.6, React 19, TypeScript 5:

| Biblioteca | Uso |
|---|---|
| Next.js App Router + Turbopack | Roteamento, SSR/CSR, build |
| `@tanstack/react-query` | Data fetching, cache e sincronização com a API |
| `zustand` | Estado global de UI (stores) |
| `react-hook-form` + `zod` + `@hookform/resolvers` | Formulários e validação |
| `@base-ui/react`, `@radix-ui/react-slot`, `shadcn`, `cmdk`, `vaul` | Componentes de UI |
| `tailwindcss` 4 + `tailwind-merge` + `class-variance-authority` + `clsx` | Estilização |
| `framer-motion` | Animações |
| `recharts` | Gráficos financeiros |
| `next-intl` | Internacionalização — plugin e provider configurados, mas os textos ainda são escritos direto em pt-BR (sem `useTranslations`) |
| `next-themes` | Tema claro/escuro |
| `nuqs` | Instalado, porém não utilizado — filtros na URL usam `useSearchParams` do `next/navigation` |
| `date-fns`, `currency.js` | Datas e valores monetários |
| `lucide-react` | Ícones |
| `sonner` | Toasts/notificações |
| `react-markdown` | Renderização de conteúdo Markdown |

**Backoffice (administração)** — Next.js 16, React 19, TypeScript 5:
propositalmente minimalista, praticamente sem dependências de UI externas, com
`@uiw/react-md-editor` para edição de documentos legais em Markdown e `recharts` só nos gráficos do
Dashboard do assistente.

---

## 3. Arquitetura

O backend segue **Clean Architecture** em quatro camadas, com dependências
apontando sempre para dentro (Presentation → Application → Domain; Infrastructure
implementa contratos do Domain):

| Camada | Projeto | Responsabilidade |
|---|---|---|
| **Domain** | `MoneyManager.Domain` | Entidades, enums, interfaces. **Zero dependências externas** (exceto `MongoDB.Bson` e `FluentValidation` para tipos base). |
| **Application** | `MoneyManager.Application` | Services, DTOs (Request/Response) e Validators. Orquestra o domínio; sem lógica de infraestrutura. |
| **Infrastructure** | `MoneyManager.Infrastructure` | MongoDB (`MongoContext`), repositórios, JWT, criptografia, IA, gateway de pagamento, fila de controle de workers. |
| **Presentation** | `MoneyManager.Api.Operational` / `MoneyManager.Api.Backoffice` | Controllers REST finos, middlewares, composição do DI (`Program.cs`). |

Regras estruturais:

- **Domain** não referencia nenhuma outra camada e não tem NuGet de infraestrutura.
- **Application** referencia apenas Domain e Observability.
- **Infrastructure** referencia Domain + Application (implementa as interfaces).
- **Infrastructure nunca é referenciada por Application ou Domain** — a ligação
  se dá por interfaces do Domain resolvidas via DI na composição root.
- O **Worker** consome diretamente Application + Infrastructure, sem passar por HTTP.
- **Não usamos CQRS nem MediatR** neste projeto.

### Padrões-chave

- **Repository Pattern** — toda query ao MongoDB passa por um `IRepository<T>`.
- **Unit of Work** (`IUnitOfWork`) — centraliza o acesso aos repositórios, inclusive
  em operações com múltiplas coleções. O `SaveChangesAsync` atual é no-op: as
  operações MongoDB são executadas pelos repositórios e não há transação automática
  entre coleções.
- **Erros por exceção** — os services lançam exceções específicas
  (`KeyNotFoundException`, `InvalidOperationException`, `ConcurrencyException`,
  `PremiumRequiredException`, `AssistantUnavailableException`, `AssistantQuotaExceededException`,
  `BankMcpKeyExpiredException`, `UserTokenException`, `EmailSendLimitException`…) que o
  `ExceptionHandlingMiddleware` converte em status HTTP. Não há Result/Union pattern. Quando o
  frontend precisa distinguir o motivo, o corpo de erro (`ApiErrorResponse`) traz `code` (ex.:
  `token_expired`) e, nos limites, `retryAfterSeconds` (também no cabeçalho `Retry-After`); nos
  demais erros os dois vêm nulos.
- **Soft Delete** — exclusões de dados do usuário marcam `IsDeleted = true`.
  Exceções intencionais com delete físico: o fluxo LGPD (`AccountDeletionService`,
  que apaga todas as coleções de `UserDataCollections`), a exclusão de contas inativas pelo admin
  (executada pelo Worker com a variante administrativa do mesmo serviço), a limpeza de dados órfãos do
  Backoffice (`OrphanUserDataCleanupService`) e a desvinculação de conexão bancária (`BankConnectionService`), além dos
  arquivos temporários de importação de fatura (`CreditCardInvoiceImportFile`) e de
  extrato (`AccountStatementImportFile`), apagados ao fim do processamento e expirados por
  TTL de 24 horas.
- **User Isolation** — consultas de dados do usuário devem filtrar por `UserId`.
  O `Repository<T>.GetByIdAsync` atual filtra apenas por ID; ao usá-lo, o service
  deve verificar se o registro pertence ao usuário antes de utilizá-lo.
- **Injeção por construtor** — dependências nunca instanciadas com `new()`;
  registradas em `Program.cs` ou em métodos de extensão (`ServiceCollectionExtensions`).
- **Async/await em tudo** — sem `.Result`/`.Wait()`; sem fire-and-forget fora de
  background workers explícitos.

---

## 4. Aplicações do monorepo

### 4.1 API Operacional — `src/APIs/MoneyManager.Api.Operational`

API REST principal consumida pelo Frontend Web. Expõe todas as funcionalidades
financeiras do usuário autenticado. Controllers atuais:

`Auth`, `Users`, `Profile`, `Categories`, `Accounts`, `Transactions`, `Budgets`,
`CreditCards`, `CreditCardTransactions`, `CreditCardInvoiceImports`, `AccountStatementImports`, `RecurringTransactions`, `Reports`, `Dashboard`,
`FinancialHealth`, `BankConnections`, `Subscriptions`, `Receipts`, `Documents`,
`Onboarding`, `Settings`, `UserReports`, `AccountDeletion`, `Webhooks`, `Admin`, `Assistant`,
`AssistantConversations`, `AssistantActions`, `EmailPreferences`.

Destaques:

- **JWT em cookie httpOnly**, com logout que revoga o token (`TokenBlacklistService`). O access
  token dura `Jwt:ExpirationHours` (1 hora em produção) e o refresh token, 7 dias, rotacionado a
  cada uso. `POST /api/auth/refresh` lê o cookie `mm_refresh_token`, busca o dono do token por
  `IUserRepository.GetByRefreshTokenAsync` (índice parcial `refreshToken_partial` em
  `users.refreshToken`, só nos documentos com o campo), recusa token inexistente, expirado ou de
  usuário excluído com `401`, grava novos cookies e devolve o novo access token também no corpo
  (`Token`), como o login. Não usa o rate limit `auth`. O logout chama
  `IAuthService.RevokeRefreshTokenAsync`, que limpa `RefreshToken` e `RefreshTokenExpiry`, para
  que a sessão não seja renovada depois; se essa limpeza falhar, o logout continua (revoga o
  access token e remove os cookies) e a falha vai para o log com o ID do usuário e o tipo do erro.
  O Web renova a sessão sozinho: um `401` de sessão vencida chama o refresh (uma chamada por aba)
  e repete a requisição uma vez; o `hydrate` faz o mesmo ao abrir o Web em nova aba. Detalhes em
  `docs/NEXTJS-GUIDE.md`.
- **Presença dos usuários** (`UserPresenceService`, especificação 012) — depois de cada login
  bem-sucedido (inclusive o login automático do cadastro), o `AuthController` chama
  `IUserPresenceService.RecordLoginAsync` com o header `User-Agent`. O serviço grava, em um único
  upsert atômico na coleção `user_presences` (um documento por usuário, índice único em
  `userId`), o contador de logins, primeiro e último login, último acesso, dias distintos com
  acesso (contados no dia de Brasília) e a plataforma (`Mobile`, `Desktop` ou `Unknown`, derivada
  do User-Agent, que não é guardado). Não guarda IP, nome nem e-mail. Login com falha não grava
  nada. Falha ao gravar a presença nunca impede o acesso: o serviço não propaga a exceção e
  registra um aviso no log só com o ID do usuário e o tipo do erro. Cada renovação de sessão
  bem-sucedida (`POST /api/auth/refresh`) chama `RecordSessionRefreshAsync`, que atualiza último
  acesso, dia ativo e plataforma sem contar login (sem documento prévio, cria com
  `loginCount = 0`).
- **Confirmação de e-mail** (`EmailConfirmationService`, especificação 013) —
  o cadastro (`AuthService.RegisterAsync`) define `EmailConfirmationDeadline` = cadastro + 7 dias,
  emite um token de 7 dias e enfileira o `EmailConfirmation` com o link
  `{Email:WebBaseUrl}/confirm-email?token=…`; falha ao enfileirar não impede o cadastro (fica no
  log só com o ID do usuário). A troca de e-mail (`UserProfileService.UpdateEmailAsync`, só quando
  o endereço muda, não só maiúsculas) zera `EmailConfirmedAt`, define novo prazo de 7 dias,
  invalida os tokens de confirmação anteriores, enfileira a confirmação para o endereço novo e o
  `EmailChangedNotice` para o antigo (o endereço novo não aparece no aviso).
  `POST /api/auth/confirm-email` (anônimo, rate limit `auth`) recebe `{ token }`: token válido
  grava `EmailConfirmedAt` (só se o e-mail da conta ainda for o do token) e invalida os demais
  tokens de confirmação → `{ status: "Confirmed" }`; e-mail já confirmado →
  `{ status: "AlreadyConfirmed" }`; senão `400` com `code` `token_invalid` (desconhecido, de outra
  finalidade ou substituído por um mais novo), `token_expired`, `token_used` ou
  `token_email_mismatch` (emitido para um endereço que não é mais o da conta).
  `POST /api/auth/resend-confirmation` (autenticado) invalida os links anteriores e enfileira um
  novo (`{ status: "Sent" }`, ou `AlreadyConfirmed` sem enviar nada); acima de 1 envio a cada 3
  minutos ou de 5 em 24 horas (`EmailSendLimits`, contados nos itens `EmailConfirmation` do usuário
  em `email_outbox`, inclusive os do cadastro e da troca) responde `429` com `code`
  `email_send_limit` e `retryAfterSeconds`. `GET /api/auth/me` passa a devolver `emailConfirmed`,
  `emailConfirmationDeadline` (vazio nos usuários anteriores à confirmação, que não têm prazo) e
  o `email` atual do cadastro (não o do token, que fica desatualizado após a troca).
- **Bloqueio por e-mail não confirmado** (`EmailConfirmationEnforcementService` +
  `EmailConfirmationEnforcementMiddleware`, especificação 013) — com
  `EmailConfirmation:EnforceAfterDeadline` ligado (desligado por padrão; só ligar com o envio pelo
  domínio funcionando), quem tem `EmailConfirmationDeadline` vencido e `EmailConfirmedAt` vazio
  recebe `403` com `code` `email_not_confirmed` em toda requisição autenticada a endpoint
  `[Authorize]`. Passam sempre as rotas anônimas (ou sem autorização) e as ações com
  `[AllowUnconfirmedEmail]`: `GET api/auth/me`, `POST api/auth/refresh`, `POST api/auth/logout`,
  `POST api/auth/resend-confirmation`, `POST api/auth/confirm-email`, `GET api/profile`,
  `POST api/profile/update-email`, `GET api/accountdeletion/data-count` e
  `POST api/accountdeletion/delete-account`. Usuários sem prazo (anteriores à confirmação),
  confirmados, excluídos ou inexistentes nunca são bloqueados. A situação (o prazo, não a decisão)
  fica em `IMemoryCache` por 60 s por usuário — no máximo uma consulta por minuto por usuário
  ativo, e o bloqueio começa na hora do prazo mesmo em cache; a confirmação pelo link, a troca de
  e-mail (novo prazo) e a redefinição de senha (que confirma o e-mail) removem a entrada, então o
  desbloqueio vale na próxima requisição, sem novo login. Como o blacklist de tokens, o cache é
  da instância (a API roda com uma). Falha na consulta não bloqueia (aviso no log só com o ID do
  usuário). A requisição recusada é registrada no log só com o ID do usuário.
- **Recuperação de senha** (`PasswordResetService`, especificação 013) —
  `POST /api/auth/forgot-password` (anônimo, rate limit `auth`) recebe `{ email }` e responde
  sempre `200` com a mesma `message`, exista a conta ou não, e só depois de um tempo mínimo de
  600 ms (`MinimumResponseTime`), para não revelar quais e-mails estão cadastrados. Só uma conta
  existente e não excluída recebe o link: emite um token de 1 hora (invalidando os links de
  recuperação anteriores) e enfileira o `PasswordReset` com `{Email:WebBaseUrl}/reset-password?token=…`.
  O limite de 1 envio a cada 3 minutos e 5 em 24 horas (`EmailSendLimits`, sobre os itens
  `PasswordReset` do usuário em `email_outbox`) e as falhas ao enfileirar ficam só no log, sem
  mudar a resposta. `POST /api/auth/reset-password` (anônimo, rate limit `auth`) recebe
  `{ token, newPassword }` (regras de senha do cadastro, `PasswordRules`): grava a nova senha,
  consome o token, limpa o refresh token (encerra as sessões renováveis; o access token já emitido
  vale até vencer), confirma o e-mail se ainda não estava (invalidando os links de confirmação),
  invalida os demais links de recuperação e enfileira o `PasswordChanged` → `204`. Token
  desconhecido, de outra finalidade, substituído ou de conta excluída → `400` com `code`
  `token_invalid`; vencido → `token_expired`; usado → `token_used`; emitido para um endereço que
  não é mais o da conta → `token_email_mismatch`.
- **Tokens de uso único por e-mail** (`UserTokenService`, coleção `user_tokens`) — 32 bytes
  aleatórios em Base64Url no link; no banco só o hash SHA-256 (`tokenHash`, índice único), com
  finalidade (`UserTokenPurpose`), e-mail de referência, validade, uso e invalidação. Emitir um
  token invalida os anteriores do usuário com a mesma finalidade; invalidar só marca
  `InvalidatedAt`. O consumo é uma atualização condicional (não usado, não invalidado, não
  vencido), então dois cliques no mesmo link não o consomem duas vezes. O MongoDB apaga cada token
  7 dias depois de `expiresAt` (índice TTL `expiresAt_ttl`), para um link vencido ainda ser
  reconhecido como vencido. Nenhum log registra token ou endereço.
- **Desativação dos lembretes de ausência sem login** (`InactivityReminderOptOutService`,
  `EmailPreferencesController`, especificação 014) — o link do lembrete leva um token da
  finalidade `InactivityReminderOptOut`, emitido por `IUserTokenService.IssueReusableAsync`
  (válido por 90 dias, `InactivityReminderOptOutService.TokenValidity`). Diferente dos demais, ele
  não invalida os anteriores ao ser emitido e não é consumido: `ValidateReusableAsync` só recusa
  token desconhecido, de outra finalidade, invalidado (`token_invalid`) ou vencido
  (`token_expired`), então o mesmo link funciona mais de uma vez. Token de conta excluída ou
  inexistente também é `token_invalid`. A desativação usa
  `IUserSettingsRepository.DisableInactivityRemindersAsync` (mantém a data original). Rotas
  anônimas (não passam pelo bloqueio de e-mail não confirmado), com o rate limit próprio
  `email-preferences` (`EmailPreferencesRateLimiterPolicy`: 20 por minuto por IP, separado do
  `auth`, que é global): `POST api/email-preferences/inactivity-reminders/opt-out` (`{ token }`,
  chamado pela página do Web `/email-preferences/opt-out?token=…`, montada por
  `BuildOptOutPageLink`), `POST api/email-preferences/inactivity-reminders/one-click?token=…`
  (cancelamento em um clique do cabeçalho `List-Unsubscribe-Post`, sempre `200` sem corpo para não
  revelar se o token vale) e `GET` na mesma rota, que só redireciona para a página do Web. Logs
  só com o ID do usuário ou o código da recusa.
- **Categorias padrão** (`POST /api/categories/defaults`, `CategoryService.CreateDefaultsAsync`):
  cria as categorias da lista `DefaultCategorySeed` (`Domain/Seeds`) que o usuário ainda não
  tem — mesmo nome e tipo, sem diferenciar acentos e maiúsculas —, reativa as padrão excluídas
  e devolve as categorias ativas. Idempotente; acionada pelo botão "Criar categorias padrão"
  da página de categorias e da revisão da importação de fatura.
- **Análise de comprovantes por IA** (`Receipts`) — envia imagem para a API da
  Anthropic (Claude) e extrai descrição, valor, data e categoria.
- **Assistente financeiro** (`Assistant` → `AssistantService`, especificação 009, em construção e
  desligado por padrão) — `POST /api/assistant/conversations/messages` (conversa nova) e
  `POST /api/assistant/conversations/{id}/messages` (continua uma conversa do usuário; `404` se
  não existir) recebem `{ question }` (validada por `AssistantAskValidator`: obrigatória, até
  `Assistant:MaxQuestionLength`) e respondem em **streaming SSE** (`text/event-stream`, escrito
  por `SseAssistantEventWriter`, com `Cache-Control: no-cache, no-transform`,
  `X-Accel-Buffering: no` e buffering de resposta desligado). Cada evento é `event: <nome>` e
  `data: <json camelCase>`:
  `tool_start` (`toolUseId`, `toolName`, `label` — rótulo amigável da ferramenta),
  `tool_end` (`toolUseId`, `toolName`, `isSuccess`, `display` — a tabela com a fonte, só quando
  ela também é gravada), `pending_action` (`toolUseId`, `action` — cartão de confirmação de uma
  alteração proposta, logo depois do `tool_end` da ferramenta), `text_delta` (`text`), `done` (`conversationId`, `messageId`, `status`
  `Ok` ou `Refused`, `remainingQuota`, `costUsd`) e `error` (`conversationId`, `messageId`,
  `status` `Error` ou `Timeout`, `errorCode`, `message` amigável; o texto já recebido deve ser
  descartado). Cada `tool_start` tem o seu `tool_end` (as ferramentas de uma volta abrem todas
  antes de executar em paralelo) e o último evento é sempre um único `done` ou `error`. O texto
  gravado na resposta é exatamente a concatenação dos `text_delta`: o marcador de recusa não é
  enviado, os espaços nas pontas são descartados e o texto de uma volta que pediu ferramentas fica
  separado do da seguinte por uma linha em branco. O contrato do serviço é `IAssistantEventWriter`
  (`OpenAsync` e `WriteAsync`): o stream só abre depois das verificações e da gravação da pergunta,
  então as recusas abaixo continuam com status HTTP; depois de aberto, toda falha vira `error`. Se o
  cliente desconectar, a pergunta sai de `Processing` como `Error` (`client_cancelled`) e nenhum
  evento é enviado. Antes de chamar o modelo, as recusas seguem esta ordem: sem premium
  ativo (verificado no banco a cada pergunta) → `403`; assistente desligado, sem prompt ativo ou
  sem chave da Anthropic → `503` (`AssistantUnavailableException`); teto de custo do mês atingido
  → `503` (`AssistantCostCapReachedException`); sem consentimento na versão atual
  (`Assistant:ConsentVersion`) → `428` (`AssistantConsentRequiredException`); cota do dia
  esgotada → `429` com o horário de renovação (`AssistantQuotaExceededException`); outra pergunta
  do usuário em andamento → `409` (`AssistantQuestionInProgressException`). Esses limites ficam em
  `AssistantAccessService`: a cota (`AssistantSettings.DailyQuota`) conta as perguntas do dia de
  Brasília em `Processing`, `Ok` ou `Refused` (erro e timeout não consomem; conversa excluída não
  devolve cota); o teto soma o `CostUsd` de todas as mensagens do mês de Brasília contra
  `AssistantSettings.MonthlyCostCapUsd`; uma pergunta presa em `Processing` há mais que o dobro de
  `Assistant:TimeoutSeconds` vira `Error` (`stale_processing`) antes da contagem. Uma segunda
  pergunta simultânea esbarra no índice único parcial e o repositório converte a chave duplicada
  em `409`. A rota tem ainda o rate limit `assistant` (`AssistantRateLimiterPolicy`: janela fixa
  de um minuto por usuário, `Assistant:RateLimitPerMinute`, `429`). `GET /api/assistant/quota`
  devolve perguntas usadas e restantes, renovação, disponibilidade (`unavailableReason`:
  `disabled` ou `cost_cap_reached`) e situação do consentimento; `POST /api/assistant/consent`
  (`{ version }`, validado por `AssistantConsentValidator`) registra o aceite em `UserSettings`
  (`400` se a versão não for a atual). As duas exigem premium. O loop chama o modelo, executa as ferramentas pedidas em
  paralelo e devolve os resultados (`is_error` nos erros de argumento) até a resposta só com
  texto, até `Assistant:MaxIterations` voltas (6) ou `Assistant:TimeoutSeconds` segundos (60); cada
  chamada ao modelo tem até `Assistant:MaxOutputTokens` tokens de saída (8000). Falha do
  provedor, recusa do modelo, resposta cortada (`max_tokens`), limite de voltas e tempo esgotado
  viram resposta amigável com status `Error` ou `Timeout` e `ErrorCode`. Recusa fora do domínio
  é reconhecida pelo marcador `[FORA_DO_DOMINIO]`, pedido no contexto de cada pergunta e
  retirado do texto, e grava `Refused`. A pergunta é gravada em `Processing` antes do loop e
  recebe o status final; a resposta grava modelo, versão do prompt, tokens (inclusive de
  cache), custo, latência, voltas, chamadas de ferramenta com resumo, até 5 tabelas e a cópia dos
  cartões de confirmação (`actionProposals`). O
  histórico enviado ao modelo tem só texto das últimas `Assistant:HistoryMessages` mensagens
  concluídas; quando há histórico, o contexto da pergunta avisa que as consultas das respostas
  anteriores foram feitas e não são reenviadas (sem o aviso, o modelo dizia que os valores de antes
  não tinham sido verificados). Logs só com IDs, contagens, nomes de ferramenta, `ErrorCode` e durações.
- **Conversas e avaliações do assistente** (`AssistantConversations` →
  `AssistantConversationService`, especificação 009) — todas exigem premium (`403`) e devolvem
  `404` para conversa ou mensagem inexistente, excluída ou de outro usuário.
  `GET /api/assistant/conversations?page=&pageSize=` (`PagedResultDto`, até 50 por página,
  `AssistantConversationListValidator`) lista as conversas não excluídas da mais recente
  (`lastMessageAt`) para a mais antiga; `GET /api/assistant/conversations/{id}/messages` devolve
  a conversa e as até 200 mensagens mais recentes em ordem cronológica, com status, tabelas
  gravadas (`displayBlocks`), cartões de confirmação com a situação atual (`pendingActions`;
  proposta pendente vencida, ou já apagada pelo índice TTL, aparece como `Expired`) e avaliação; `PATCH /api/assistant/conversations/{id}`
  (`{ title }`, de 1 a 60 caracteres, `AssistantConversationRenameValidator`) renomeia;
  `DELETE /api/assistant/conversations/{id}` faz soft delete (`204`), e uma pergunta para a
  conversa excluída também recebe `404`; `POST /api/assistant/messages/{id}/feedback`
  (`{ rating: "up"|"down", reason?, comment? }`, `AssistantFeedbackValidator`: motivo do 👎 entre
  `wrong`, `misunderstood`, `slow` e `other`, comentário até 500 caracteres) grava a avaliação de
  uma resposta do assistente, substituindo a anterior e mantendo a data da primeira (`400` para
  pergunta do usuário; o motivo do 👍 é ignorado). Renomear, excluir, avaliar e registrar uma
  nova resposta alteram só os campos envolvidos (`UpdateTitleAsync`, `SoftDeleteAsync`,
  `SetFeedbackAsync`, `RecordMessagesAsync`), sem substituir o documento, para uma operação não
  desfazer a outra. O comentário da avaliação não vai para o log.
- **Alterações propostas pelo assistente** (`AssistantActions` → `AssistantActionService`,
  especificação 009) — a ferramenta `propor_recategorizacao` só grava uma proposta pendente
  (`AssistantPendingAction`, prazo de 10 minutos); a gravação acontece fora do loop do modelo,
  quando o usuário clica no cartão. `POST /api/assistant/actions/{id}/confirm` exige premium,
  confere dono (`404` para inexistente ou de outro usuário), situação e prazo (`409` com mensagem
  própria para cancelada ou expirada), confere de novo a transação e a categoria (`409` se a
  transação mudou de categoria depois da proposta, foi excluída ou se a categoria não existe mais)
  e grava sem mudar valores: transação de conta pela edição manual com os mesmos dados
  (`ITransactionService.UpdateAsync`); compra de cartão por `ICreditCardTransactionService.UpdateCategoryAsync`,
  que muda só a categoria de todas as parcelas, mesmo em faturas fechadas, pagas ou vencidas, sem
  tocar em valor, datas, descrição nem total das faturas (especificação 010; a edição completa da
  tela, `UpdateAsync`, continua bloqueando faturas fechadas). A troca `Pending → Confirmed` é atômica no banco
  (`TryChangeStatusAsync`) e acontece antes da gravação, então duas confirmações simultâneas
  gravam uma vez só; se a gravação falhar, a proposta volta a `Pending`. Confirmar de novo devolve
  o mesmo resultado sem gravar. `POST /api/assistant/actions/{id}/cancel` cancela a proposta
  pendente (idempotente; vencida volta como `Expired`; já confirmada → `409`). As duas devolvem o
  cartão (`AssistantPendingActionResponseDto`); `AssistantActionConflictException` vira `409` no
  `ExceptionHandlingMiddleware`. Num lote (`RecategorizeBatch`, especificação 010), a confirmação
  aceita o corpo opcional `{ transactionIds }` (`ConfirmAssistantActionRequestDto`, validado por
  `ConfirmAssistantActionRequestValidator`: lista vazia, id malformado ou mais de 50 → `400`; sem
  corpo, todas as transações; id fora do lote → `400`). Depois da mesma reserva atômica, cada item
  selecionado é conferido de novo e gravado pela edição manual: conflito marca só o item como
  `Failed`, com o motivo, e erro inesperado marca `Failed` com mensagem genérica e vai para o
  próximo; os não selecionados ficam `NotSelected`. A situação é gravada depois de cada item
  (`UpdateItemsAsync`), e o lote **não** volta a `Pending`, porque parte dele pode já ter sido
  gravada. Na proposta individual o corpo é ignorado.
- **Importação de fatura de cartão por IA** (`CreditCardInvoiceImports` →
  `CreditCardInvoiceImportService`) — upload multipart (`creditCardId` + `files`) de
  **um PDF** (até 20 MB) ou de **1 a 10 imagens** JPEG/PNG/WebP (até 10 MB cada, 40 MB no
  total), sem misturar tipos, validado por `CreateInvoiceImportValidator` (inclui a
  assinatura dos bytes do tipo declarado). Antes de gravar, cada imagem passa por
  `IImageNormalizationService` (`SkiaImageNormalizationService`, SkiaSharp, opções na
  seção `ImageNormalization`): corrige a orientação EXIF, reduz o lado maior para
  `MaxLongSide` (1568 px), aplica fundo branco e recomprime em JPEG começando em
  `InitialQuality` (85) e baixando `QualityStep` (10) até `MinQuality` (40) para caber em
  5 MB. Imagem corrompida, truncada, com tipo falso, acima de `MaxInputPixels` (60 MP)
  ou que não coube em 5 MB → `400` (`ImageNormalizationException`); biblioteca nativa
  ausente → `503` (`ImageProcessingUnavailableException`). PDFs são gravados intactos.
  Também aceita **uma planilha `.xlsx`** (até 5 MB; tipo do Excel ou `application/octet-stream`
  com extensão `.xlsx`; `.xls`, `.xlsm`, `.csv` e planilhas com senha → `400` orientando
  exportar em `.xlsx`). A planilha é convertida em texto por `ISpreadsheetTextExtractor`
  (`XlsxTextExtractor`, leitor nativo com `System.IO.Compression` + `System.Xml`, sem pacote)
  e só o texto (`SpreadsheetText`, `text/plain`: `[Aba: nome]` e uma linha por linha da
  planilha com o número original e as células separadas por TAB) é gravado — o `.xlsx`
  nunca. Regras do leitor (`InvalidSpreadsheetException` → `400`): assinatura ZIP e
  `[Content_Types].xml` com `spreadsheetml.sheet.main+xml` (OLE/CFB e `macroEnabled`
  recusados); até 200 entradas, 20 MB por parte e 50 MB no total contados na leitura,
  taxa de compressão até 100:1 (avaliada a partir de 1 MB lido); XML com
  `DtdProcessing.Prohibit` e sem resolver; lê só workbook, rels, `sharedStrings`, `styles` e
  abas visíveis (macros, links externos, desenhos, comentários e caches nunca são abertos;
  fórmulas só pelo valor calculado); até 10 abas visíveis, 5.000 linhas não vazias e 50
  colunas, células cortadas em 500 caracteres com alerta `CellTruncated`; datas seriais
  (sistemas 1900, com o falso 29/02/1900, e 1904) viram `yyyy-MM-dd` e números saem em
  cultura invariante. No Worker, o texto gravado volta como `SpreadsheetContent` para a
  **conferência anti-alucinação** do `InvoiceImportReviewService`: o valor de cada item
  precisa estar na linha citada (aba + linha) e, se a linha tiver data, a data também;
  senão o item recebe o alerta bloqueante `NotFoundInSpreadsheet` ("não encontrado na
  planilha"), que não se corrige editando — o item precisa ser desmarcado. O cartão precisa ser do usuário (senão `404`),
  não pode ser sincronizado pelo Open Finance nem ter outro job `Queued`/`Processing`
  (`409`, via `InvoiceImportConflictException`). Grava os arquivos e depois o job
  `Queued` e responde `202`; o processamento é do `InvoiceImportWorker` (seção 4.3).
  Também aceita **um OFX de cartão** (até 5 MB, especificação 016), reconhecido pela
  extensão `.ofx` ou pelo conteúdo (`OFXHEADER`/`<OFX>`), nunca pelo MIME, sem misturar
  com outros tipos (`SourceType = Ofx`). O OFX é lido na própria requisição, **sem IA, sem
  Worker e sem gravar o arquivo**: `IOfxCreditCardStatementReader` lê o bloco `CCSTMTRS`,
  o `InvoiceImportOfxConverter` gera os itens e o `InvoiceImportReviewService` monta a
  revisão (mês de referência pela data mais recente e fechamento pelo `ClosingDay`; fatura
  ainda não fechada é aceita com o alerta `InvoiceNotClosed`; nota `HolderNotInformed` sobre
  cartões adicionais). O job é gravado já em `AwaitingReview`, com `ProcessingStartedAt` e
  `ProcessedAt`, e a resposta é `201` (mesmo contrato de `id` e `status`). OFX inválido, de
  conta, com mais de um cartão, sem lançamentos, só com pagamentos ou sem datas → `400`
  (`InvalidInvoiceFileException`) sem criar job. A confirmação é a mesma dos demais formatos
  e aceita a fatura OFX com fechamento futuro, cadastrando na fatura ainda aberta. O log
  traz só contagens (lançamentos, itens, bloqueados e já importados).
  Também lista os cartões elegíveis, consulta/lista as importações do usuário (as 20
  mais recentes) e descarta (`AwaitingReview`/`Failed` → `Discarded` com soft delete;
  outros estados → `409`).
  **Confirmação** (`POST /{id}/confirm`, `ConfirmInvoiceImportValidator` +
  `ConfirmAsync`): recebe os titulares escolhidos e os itens a cadastrar já editados;
  só aceita job `AwaitingReview` e troca para `Confirming` com versão otimista (duplo
  clique/outra aba → `409`). Antes de gravar, revalida contra o cadastro **atual**:
  cartão sincronizado → `409`; fechamento/vencimento com diferença acima de 3 dias →
  `409` até ajustar o cartão; mais de um titular sem escolha, item/titular/categoria
  inexistente ou item com alerta bloqueante não corrigido → `400`
  (`InvoiceImportValidationException`, com a lista de problemas) sem criar nada. Itens
  de titulares não escolhidos nunca são criados; itens já importados (fingerprint) são
  pulados. Cada item vira transação pelo `CreditCardTransactionService` com origem
  **`invoice_import`**, que aceita faturas `Closed`/`Overdue`/`Paid`, grava na fatura do
  mês importado (`TargetReferenceMonth`; mês já fechado sem fatura nasce `Closed`) e
  começa o parcelamento em X (`FirstInstallmentNumber`: 1/N → parcelamento completo,
  X/N → só X..N com a numeração original, nada em fatura anterior), gravando
  `InvoiceImportId` em todas as parcelas e `ImportFingerprint` só na do mês importado.
  O valor do documento é o da parcela (total da compra = parcela × N). Falha no meio
  devolve o job a `AwaitingReview`; repetir não duplica. No fim, `Confirmed` com
  contadores (`Result`) e `SelectedHolders` (base da pré-seleção da próxima importação).
  A origem `invoice_import` e seus campos são recusados no cadastro manual
  (`CreateCreditCardTransactionValidator`).
- **Importação de extrato de conta** (`AccountStatementImports` → `AccountStatementImportService`,
  especificação 011: OFX, PDF, imagens e `.xlsx`, com telas Web em `/accounts/statement-imports`)
  — rotas em
  `/api/account-statement-imports`:
  - `GET /accounts` lista as contas `Checking`, `Savings` e `Investment` do usuário, não
    excluídas, com `IsSyncedByOpenFinance` e o motivo (`BlockedReason`). A regra fica em
    `AccountStatementImportEligibilityService`: conta sincronizada é a ligada a uma
    `BankConnection` não excluída e não `Disconnected` (inclui `Error`) por um
    `SelectedBankAccount` com `MoneyManagerEntityType = "Account"`;
  - `POST` (multipart `accountId` + `files`, até 42 MB), validado por
    `CreateStatementImportValidator`, aceita um único tipo por envio: **um OFX** (até 5 MB), **um
    PDF** (até 20 MB), **1 a 10 imagens** JPEG/PNG/WebP (até 10 MB cada e 40 MB no total) ou **uma
    planilha `.xlsx`** (até 5 MB). O OFX é reconhecido pela extensão `.ofx` ou pelo conteúdo
    (`OFXHEADER`/`<OFX>`), nunca pelo MIME; PDF e imagens precisam da assinatura do tipo; `.xlsx`
    com senha (arquivo OLE) é recusado. Tipos misturados, limites excedidos e outros formatos
    (`.xls`, `.xlsm`, `.csv`, `.qif`…) → `400` com orientação para exportar em OFX, PDF ou `.xlsx`;
  - o service confere a conta: de outro usuário, inexistente ou excluída → `404`; `Cash` → `400`
    (`StatementImportValidationException`); sincronizada ou com job `Queued`/`Processing` → `409`
    (`StatementImportConflictException`);
  - o OFX é lido na própria requisição por `IOfxStatementReader` (arquivo inválido ou sem
    lançamentos → `400`, `InvalidStatementFileException`). Cada lançamento vira item com valor
    positivo (negativo = despesa, positivo = receita) e `FITID`;
  - a categoria sugerida (`StatementImportCategorySuggestion`, usada também pelo Worker) é a da
    transação mais recente do usuário no último ano com a mesma descrição normalizada e o mesmo
    tipo; sem ela, na leitura por IA, a categoria do usuário do tipo do item com o nome da dica
    da IA. A categoria precisa existir e ser do tipo do item;
  - `StatementImportReviewService` aplica regras, fingerprint, comparação com a conta e o alerta
    de período já importado. O job é gravado direto em `AwaitingReview`, sem guardar arquivo, e a
    resposta é `201` com o job completo e `AccountBalanceAtStatementDate`;
  - PDF, imagens e planilha não são lidos na requisição: as imagens são normalizadas
    (`IImageNormalizationService`, JPEG ≤ 5 MB) e a planilha é convertida em texto
    (`ISpreadsheetTextExtractor` + `SpreadsheetText`; o `.xlsx` não é gravado). Os arquivos vão para
    `account_statement_import_files` antes do job (se o job não puder ser gravado, são removidos), o
    job nasce `Queued` e a resposta é `202` com o job. Imagem inválida ou planilha fora das regras
    → `400`; processamento de imagem indisponível → `503`. O processamento é do
    `StatementImportWorker` (seção 4.3);
  - `GET` lista as 20 importações mais recentes. `GET /{id}` devolve uma importação do usuário
    (senão `404`), com o saldo da conta na data do extrato quando está em revisão;
  - `DELETE /{id}` descarta (`AwaitingReview`/`Failed` → `Discarded` com soft delete; outros
    estados → `409`);
  - `POST /{id}/confirm` (`ConfirmStatementImportValidator` + `ConfirmAsync`) recebe os itens a
    cadastrar já editados (data, descrição, valor, `Income`/`Expense` e categoria). Só aceita job
    `AwaitingReview`. Antes de gravar, revalida contra o cadastro **atual**, numa cópia do job:
    conta inexistente → `404`; sincronizada → `409`; item de outra importação, categoria de outro
    usuário, excluída ou de tipo diferente do item e item com alerta bloqueante não corrigido →
    `400` (`StatementImportValidationException`, com a lista de problemas), sem criar nada. As
    regras e a comparação com a conta são reaplicadas: item que nesse momento está **já
    cadastrado** ou **já importado** nunca é criado e conta como pulado; possível duplicado
    escolhido é criado;
  - a troca `AwaitingReview` → `Confirming` é atômica (`TryStartConfirmingAsync`: status e versão
    lida no filtro), então duplo clique ou outra aba recebem `409`. Cada item vira transação pelo
    `TransactionService.CreateAsync` (que atualiza o saldo) com `Source = "statement_import"`,
    `Status = Completed`, `StatementImportId`, `ImportFingerprint` (o da leitura, mesmo com o
    item editado) e `ClientRequestId` `statement-import:{job}:{item}`;
  - falha no meio devolve o job a `AwaitingReview` com os itens originais. A nova confirmação
    pula pelo fingerprint o que já foi criado, então não duplica. No fim, `Confirmed` com
    `Result` (criados, pulados e efeito líquido no saldo). A origem `statement_import`,
    `StatementImportId` e `ImportFingerprint` são recusados no cadastro manual de transações
    (`CreateTransactionValidator`).
- **Open Finance / conexões bancárias** (`BankConnections`) — sincronização de
  transações via MCP bancário (Pluggy). **Invariante importante** (`BankConnectionService.
  SyncConnectionAsync`): o `ClosingDay`/`BillingDueDay` do cartão é corrigido a
  partir dos dados do banco **antes** de importar as transações do período, e a
  fatura "Aberta" (`CreditCardInvoiceService.UpdateOrCreateOpenInvoiceAsync`) é
  sempre resolvida pelo mês de referência (`ReferenceMonth`) implicado pela data
  de fechamento reportada pelo banco — nunca por "a fatura Aberta mais antiga".
  Inverter essa ordem ou voltar a escolher a fatura por ordenação reintroduz o
  bug de faturas exibidas ao usuário sem nenhuma transação vinculada (transações
  associadas a uma fatura-irmã divergente por terem sido calculadas com um
  `ClosingDay` desatualizado). O upsert de transações sincronizadas
  (`UpsertCreditCardTransactionAsync`) também reavalia e realinha o `InvoiceId`
  de transações já existentes (`RepairInvoiceLinkAsync`) sempre que o `ClosingDay`
  atual do cartão implicar um mês de referência diferente do vinculado — exceto
  transações de origem `invoice_import`, que ficam na fatura escolhida na importação.
  **Conciliação com faturas importadas** (cartão vinculado ao Open Finance depois de
  uma importação): antes de criar uma compra `POSTED` que não existe por `ExternalId`,
  o sync procura no mesmo cartão uma transação de origem **`invoice_import`** sem
  `ExternalId`, com o mesmo valor (o da parcela) e data da compra com até 1 dia de
  diferença. Se encontrar, **adota** essa transação: grava `ExternalId` e
  `OpenBankingCategoryId` (a categoria só é preenchida se estiver vazia) e mantém
  descrição, valor e fatura, sem criar outra. A correspondência é um-para-um dentro do
  sync (desempate: data mais próxima, descrição normalizada igual, parcela mais
  antiga); transações já conciliadas, manuais, de comprovante ou do próprio sync nunca
  são adotadas; compras `PENDING` e compras sem correspondência seguem o fluxo normal.
  **Conciliação com extratos importados** (conta vinculada ao Open Finance depois de uma
  importação de extrato): no sync de cada conta, as candidatas são carregadas uma única vez
  (`GetByAccountInPeriodAsync`, a partir de 1 dia antes do início da janela do sync): transações
  da própria conta de origem **`statement_import`**, receita ou despesa, sem `ExternalId` e não
  excluídas (`StatementImportReconciliation.IsCandidate`). Antes de criar um lançamento que não
  existe por `ExternalId`, `UpsertTransactionAsync` procura uma candidata com o mesmo valor, a
  mesma direção (valor negativo do banco = despesa) e data com até 1 dia de diferença
  (`StatementImportReconciliation.FindMatch`; desempate: data mais próxima, descrição semelhante
  pela regra de `StatementImportText.LookAlike`, transação mais antiga). Se encontrar, **adota**
  a transação: grava `ExternalId` e `OpenBankingCategoryId` (a categoria só é preenchida se
  estiver vazia), mantém descrição, valor, data e categoria e não cria outra nem altera o saldo.
  Cada transação importada é adotada no máximo uma vez por sync; as de outras origens (manual,
  comprovante, recorrência, o próprio sync) nunca são tocadas, e o reprocessamento continua
  idempotente pelo `ExternalId`.
  **API key do Banco MCP**: fica salva no `User` (`BankMcpApiKey`, criptografada) mesmo
  depois de desconectar todos os bancos. Quando o Banco MCP a rejeita (401), o
  `GET /api/bank-connections/available` marca `BankMcpKeyExpiredAt` e responde
  `apiKeyExpired: true`. A `BankMcpKeyExpiredException` vira **422**, nunca 401,
  porque o frontend desloga ao receber 401. Em Bancos e Contas, o aviso de chave
  expirada só aparece para quem tem banco conectado; sem bancos e com a chave válida,
  a página oferece remover a chave (`DELETE /api/bank-connections/api-key`,
  recusado com 400 enquanto houver conexões) ou abrir a vinculação de contas.
- **Assinaturas / pagamento** (`Subscriptions`) — cobrança via gateway EfiBank.
- **Fluxo LGPD** (`AccountDeletion`) — após conferir a senha, o `AccountDeletionService`
  tenta revogar no Banco MCP (`IBankMcpClient.DisconnectAsync`, com a chave do usuário) o
  consentimento de cada conexão bancária ativa; falha na revogação (usuário sem chave, chave
  ilegível ou expirada, serviço fora do ar) não interrompe a exclusão e fica em log só com o ID
  do usuário, o ID da conexão e o tipo do erro. Em seguida, apaga fisicamente, por consulta filtrada por `userId`, os dados do usuário em todas as
  coleções da lista única `UserDataCollections` (`Application/Services/UserDataCollections.cs`),
  nesta ordem: origens (`bank_connections`, `recurring_transactions`,
  `credit_card_invoice_import_files`, `credit_card_invoice_imports`,
  `account_statement_import_files`, `account_statement_imports`), lançamentos e faturas
  (`transactions`, `credit_card_transactions`, `credit_card_invoices`), cadastros (`accounts`,
  `credit_cards`, `categories`, `budgets`) e demais dados (`user_settings`,
  `financial_health_settings`, `patrimony_buckets`, `monthly_snapshots`, `subscriptions`,
  `user_reports`, `user_presences`, `email_outbox`, `user_tokens`, `user_inactivity_notices`) e, por fim, o assistente (`assistant_pending_actions`, `assistant_messages`,
  `assistant_conversations`). O usuário é apagado por último; se uma etapa falhar, ele é mantido e a
  exclusão pode ser repetida até concluir (não há transação entre coleções). O registro da
  assinatura é apagado, mas a cobrança no provedor de pagamento não é cancelada: quando há
  `ExternalSubscriptionId`, isso fica registrado em log só com o ID do usuário. Ficam fora do
  fluxo `admin_audit_actions` e `worker_process_logs`, que não são entidades do domínio, e
  `assistant_prompts` e `assistant_settings`, que são globais e não têm usuário.
  A contagem mostrada antes da exclusão (`GET /api/accountdeletion/data-count`) soma, com
  `CountByUserIdAsync` (contagem no banco, sem carregar documentos), todas as coleções da lista;
  a contagem por coleção fica em `UserDataCollections.CountPerCollectionAsync`.
  O serviço também tem a variante administrativa `DeleteUserAccountAsAdminAsync(userId)`, que
  exclui sem pedir a senha pelo mesmo núcleo (revogação no Banco MCP, registro da assinatura
  externa, coleções na mesma ordem e usuário por último). Ela conta cada coleção logo antes de
  apagá-la e devolve um `AccountDeletionResult` com a quantidade apagada por coleção e o total.
  Diferente do método com senha, repassa a exceção original (sem trocar por mensagem genérica)
  e não confere se a conta pode ser excluída: isso cabe a quem chama. Quem a usa é o
  `InactiveAccountDeletionWorker` (exclusão de contas inativas, definição 015).
  Concluída a exclusão, o `AccountDeletionController` encerra a sessão como no logout: revoga o
  `jti` do token em uso no `ITokenBlacklistService` e remove os cookies `mm_access_token` e
  `mm_refresh_token`.
  O teste `UserDataCollectionsTests` falha quando uma entidade de `Domain/Entities` com `UserId`
  não está na lista nem em `UserDataCollections.Exceptions` (com justificativa). A única exceção é
  `InactiveAccountDeletionRequest` (`inactive_account_deletion_requests`): o pedido de exclusão de
  conta inativa guarda só o ID do usuário e é o registro do resultado da própria exclusão, por isso
  não é apagado com a conta nem pela limpeza de órfãos.
- **ExceptionHandlingMiddleware** — erros padronizados no formato `ApiErrorResponse`
  (montado por `ApiErrorResponseFactory`).
- **EmailConfirmationEnforcementMiddleware** — depois de `UseAuthentication` e antes do rate
  limiter: `403` `email_not_confirmed` para quem passou do prazo de confirmação do e-mail, com o
  interruptor `EmailConfirmation:EnforceAfterDeadline` ligado (ver "Bloqueio por e-mail não
  confirmado").
- **Relatórios** (`Reports`) — `GET /api/reports/overview` consolida contas e
  cartões no período, em regime de competência (parcelas na data de cada parcela)
  ou de caixa (compras da fatura na data do pagamento), excluindo transferências
  entre contas próprias e pagamentos de fatura para não contar em dobro.
- **Dashboard** (`Dashboard`) — `GET /api/dashboard/summary` devolve a posição atual
  (saldo das contas, dívida em faturas não pagas e patrimônio líquido) e os próximos
  vencimentos (faturas abertas/fechadas/vencidas e recorrências dos próximos 15 dias).
  Os números do mês no frontend vêm de `/api/reports/overview` em competência, os
  mesmos da página de Relatórios.

### 4.2 API de Backoffice — `src/APIs/MoneyManager.Api.Backoffice`

API interna, exclusiva de operadores/administradores; não acessível pelo frontend
do usuário. Controllers: `Auth`, `AdminJobs`, `AdminMaintenance`,
`AdminObservability`, `AdminSubscriptions`, `AdminAssistant`, `Documents`.

Destaques:

- **RBAC** com três níveis: `Viewer`, `Operator`, `Admin`.
- **JWT com secret separado** do JWT operacional (`ADMIN_AUTH_SECRET`).
- **Fila de comandos de worker** (`WorkerCommandQueueService`) — enfileira
  `run-now`/`pause`/`resume` para os workers via MongoDB (`AdminJobsController`:
  `ScheduledTransactionWorker`, `CreditCardInvoiceWorker`, `BankSyncWorker`,
  `InvoiceImportWorker`, `StatementImportWorker`, `AssistantRetentionWorker`, `EmailOutboxWorker`,
  `InactivityNoticeWorker`, `InactiveAccountDeletionWorker`). A tela de jobs lista os jobs do catálogo
  `JobCatalog` do `AdminObservabilityController` (`ScheduledTransactionWorker`,
  `CreditCardInvoiceWorker`, `AssistantRetentionWorker`, `InactivityNoticeWorker` e
  `InactiveAccountDeletionWorker`).
- **Audit log** de todas as ações sensíveis de operadores.
- **Limpeza de dados órfãos** (`AdminMaintenanceController` →
  `OrphanUserDataCleanupService`, na Application) — órfão é o documento de uma coleção de
  `UserDataCollections` cujo `userId` está preenchido e não é igual, como texto, ao `_id` de
  nenhum usuário existente (usuários com `IsDeleted` contam como existentes; documentos sem
  `userId` nunca entram). `POST /api/admin/maintenance/orphan-user-data/simulate` (política
  `AdminOperator`) só conta, por coleção; `POST /api/admin/maintenance/orphan-user-data/delete`
  (política `AdminAdmin`) recalcula e apaga fisicamente, devolvendo o que foi apagado. As duas
  exigem `reason` com pelo menos 10 caracteres e gravam auditoria com o alvo `all`. A execução é
  interrompida se nenhum usuário for lido. Em produção, executar só após conferir a simulação e
  fazer backup.
- **Uso dos usuários** (`AdminUserActivityController` → `UserActivityAdminService`, na
  Application; especificação 012) — `GET /api/admin/user-activity` (política `AdminViewer`,
  somente leitura) lista os usuários não excluídos com a presença de cada um (contadores, último
  login, último acesso, plataforma e dias sem acesso), nome exibido (`FullName` ou `Name`) e
  plano da assinatura. Paginação no servidor (`page`, `pageSize` de 1 a 100), busca literal sem
  diferenciar maiúsculas em nome, nome completo e e-mail (`search`) e faixa por `lastAccessAt`
  (`range`: `all`, `last30`, `30to45`, `45to60`, `over60`, `noRecord`), com limites fechados no
  lado mais recente (exatamente 30, 45 ou 60 dias caem em uma só faixa). Ordem: mais tempo sem
  acesso primeiro e os sem registro no fim. Uma única agregação a partir de `users` (`$lookup`
  em `user_presences` pelo texto do `_id` e `$facet` com página, total e resumo) feita por
  `UserPresenceRepository`; o plano é buscado só para a página. O resumo (total, acessos em 7 e
  30 dias, mais de 45 e mais de 60 dias sem acesso, sem registro) considera a busca, mas não a
  faixa. `noRecordSince` traz a criação do registro de presença mais antigo, para exibir "Sem
  registro desde"; parâmetros inválidos → `400` com os erros do `UserActivityListRequestValidator`.
  Avisos de ausência (especificação 014): cada item traz `reminderSentAt`, `finalNoticeSentAt`
  e `deletionEligibleAt` do ciclo atual e `inactivityRemindersDisabledAt` (das configurações). A
  mesma agregação faz `$lookup` em `user_inactivity_notices` e `user_settings` (só esses campos) e
  descarta as datas de um ciclo anterior. Um ciclo é anterior quando o último acesso é posterior a
  `cycleAccessAt`, ou seja, a pessoa voltou a acessar depois do aviso. A faixa `finalNoticeSent`
  lista só quem tem o aviso final do ciclo atual, ordenado por `deletionEligibleAt` (quem pode ser
  excluído primeiro vem antes), e o total e a paginação respeitam a faixa. As outras faixas, a
  ordem delas e o resumo não mudam.
  Exclusão de contas inativas (especificação 015): `GET /api/admin/user-activity/{userId}/deletion-info`
  (política `AdminViewer`, somente leitura; `InactiveAccountDeletionAdminService`, na Application)
  devolve a situação da conta pela `InactiveAccountDeletionPolicy`, a data a partir da qual ela
  pode ser excluída (quando há aviso final no ciclo atual), a quantidade de documentos do usuário em
  cada coleção de `UserDataCollections` e o total (contagem no banco, feita na hora, com
  `UserDataCollections.CountPerCollectionAsync`) e quantas conexões bancárias não desconectadas
  ele tem. Só contagens: nenhum dado financeiro, nome ou e-mail. Usuário inexistente, excluído ou
  com ID fora do formato do MongoDB → `404`. A regra é uma classe pura, verificada nesta ordem e
  sem exceção pelo admin: `UserNotFound` (inexistente ou excluído); `PremiumActive` (plano
  `Premium` em `Trial`, `Active` ou `PastDue`, a mesma regra da seleção dos avisos; `Expired` e
  `Cancelled` não bloqueiam); `ReturnedAfterNotice` (há aviso de um ciclo anterior, ou seja, a
  pessoa voltou a acessar depois dele); `FinalNoticeNotSent` (sem aviso final no ciclo atual, ou
  sem `deletionEligibleAt` gravado); `GracePeriodNotOver` (aviso final enviado, mas
  `deletionEligibleAt` ainda não chegou); e `Eligible` (a partir do próprio instante de
  `deletionEligibleAt`). A referência de inatividade é a mesma da seleção dos avisos: o último
  acesso da presença; sem presença, a referência do ciclo gravado; sem ciclo, a presença mais
  antiga da base.
  Na listagem, cada item traz `deletionEligibility` com o mesmo código, calculado no momento da
  consulta. A agregação sinaliza `noticeFromPreviousCycle` (há lembrete ou aviso final de um ciclo
  anterior, sem devolver as datas antigas), para distinguir "voltou a acessar" de "aviso final não
  enviado". O plano já buscado para a página decide o premium. A regra é aplicada pela sobrecarga
  `InactiveAccountDeletionPolicy.Evaluate(InactiveAccountDeletionFacts, ...)`, a mesma usada pelo
  detalhe depois de `BuildFacts`. As faixas, a ordenação, a paginação e o resumo não mudam.
  O detalhe carrega usuário, presença, controle de avisos, assinatura e o marco da presença por
  `InactiveAccountDeletionCheck.LoadAsync`, o mesmo usado pelo Worker antes de apagar.
  Pedido de exclusão: `POST /api/admin/user-activity/{userId}/inactive-deletion` (política
  `AdminAdmin`; `Viewer` e `Operator` recebem `403`), corpo `{ confirmEmail, reason }` validado no
  controller pelo `InactiveAccountDeletionRequestValidator` (e-mail obrigatório, motivo de 10 a 500
  caracteres sem contar os espaços nas pontas). `InactiveAccountDeletionAdminService.RequestDeletionAsync`
  confere a regra (o mesmo `LoadAsync`) e o e-mail digitado, sem diferenciar maiúsculas nem espaços
  nas pontas, e grava o pedido `Pending` com o motivo e o admin (`RequestedBy`). Se o usuário já tem
  pedido ativo, devolve esse pedido com `alreadyQueued: true`, sem criar outro (índice único parcial
  e `GetActiveByUserIdAsync`). Respostas: `200` com `requestId`, `status`, `requestedAt` e
  `alreadyQueued`; `400` com `code` e `message` para conta não elegível (código da regra; em
  `GracePeriodNotOver`, também `deletionEligibleAt` e a data de Brasília na mensagem) ou e-mail
  diferente (`EmailMismatch`, via `InactiveAccountDeletionRejectedException`); `400` com `errors`
  para entrada inválida; `404` para usuário inexistente, excluído ou com ID inválido. Aceito ou
  recusado pela regra, o pedido vai para a auditoria (ação `user-activity/inactive-deletion`, alvo o
  ID do usuário, parâmetros só com o motivo, resultado com o ID do pedido ou o código da recusa);
  o e-mail digitado nunca é gravado nem registrado em log. O controller grava a auditoria por
  `IAdminAuditRecorder`, a interface do `AdminAuditService`.
  A exclusão em si é feita pelo Worker (`InactiveAccountDeletionWorker`, ver "Exclusão de contas
  inativas" na seção do Worker). Na listagem, cada item traz `deletionRequestStatus`, o pedido mais
  recente do usuário (`status`, `requestedAt`, `finishedAt`, `cancelReason` ou `errorType`, sem o
  motivo), ou nulo se nunca houve. O `$lookup` em `inactive_account_deletion_requests` fica depois
  do `$limit` da página, então não pesa no total nem no resumo. Depois de `Completed`, o usuário
  some da listagem, porque foi apagado.
- **Templates de e-mail** (`AdminEmailTemplatesController` → `EmailTemplateAdminService`, na
  Application; especificação 013) — `/api/admin/email-templates`, um template por `EmailType` na
  coleção `email_templates`. `GET` (lista) e `GET /{type}` (detalhe com o Markdown), com o
  template gravado ou, se não houver, o padrão do `EmailTemplateCatalog`; `POST /{type}/preview`
  monta o assunto e o corpo enviados, sem gravar, com os dados de exemplo do tipo e o layout fixo
  (assunto, HTML completo e texto). Os três com a política `AdminViewer`. `PUT /{type}` grava o
  assunto e o Markdown e `POST /{type}/send-test` grava na fila (`email_outbox`, sem `userId`) um
  e-mail do tipo com os dados de exemplo para o endereço informado; o Worker o envia com o template
  gravado. Os dois com `AdminAdmin` e auditoria com o alvo `email-templates`
  (`email-templates/update` com o tipo e os tamanhos, sem o conteúdo; `email-templates/send-test`
  com o endereço mascarado, `m***@dominio`). O tipo na rota é o nome do enum (ex.:
  `PasswordReset`, sem diferenciar maiúsculas); outro valor → `404`. O preview e o `PUT` são
  validados por `EmailTemplateUpdateValidator` (assunto obrigatório em uma linha, até 200
  caracteres; corpo obrigatório até 20.000; só placeholders permitidos para o tipo, no assunto e
  no corpo; obrigatórios presentes no corpo; nenhum placeholder incompleto) e o envio de teste por
  `EmailTemplateSendTestValidator` (um único endereço); inválido → `400` com as mensagens. O
  Markdown é convertido ao salvar e na pré-visualização por `EmailTemplateMarkdownConverter`
  (`Markdig`, só na API Backoffice): HTML digitado vira texto, o texto puro tem o endereço de cada
  link entre parênteses e os placeholders são preservados, inclusive dentro de links
  (`EmailTemplateMarkdown` troca-os por marcadores antes da conversão). Na subida, o
  `EmailTemplateSeeder` cria os templates padrão que faltarem, sem alterar os existentes; se o
  banco falhar, a API sobe e o Worker usa o padrão do código.
- **Assistente financeiro** (`AdminAssistantController` → `AssistantAdminService`,
  `AssistantMetricsService` e `AssistantMessageExplorerService`, na Application; especificação 009).
  - **Dashboard** (`GET /api/admin/assistant/metrics` e `GET /api/admin/assistant/tools/metrics`,
    política `AdminViewer`):
    - **Período:** `from` e `to` em datas de Brasília, com os dois dias incluídos; sem datas,
      os últimos 30 dias. `AssistantMetricsRequestValidator` exige as duas datas ou nenhuma,
      início até o fim, no máximo 366 dias e `granularity` `day` ou `week`.
    - **Leitura:** as mensagens do período e do período anterior de mesmo tamanho vêm por
      `GetForMetricsAsync`, sem conteúdo (sem pergunta, resposta, tabelas, argumentos ou resumo
      das ferramentas), até 100.000 por consulta. Acima disso, a resposta vem com
      `isTruncated`.
    - **KPIs** (calculados em memória):
      - perguntas: mensagens do usuário;
      - usuários ativos;
      - satisfação: 👍 / (👍 + 👎) e taxa de respostas avaliadas;
      - taxa de erro: perguntas `Error` ou `Timeout` / perguntas;
      - latência p50 e p95, pela posição mais próxima, sobre `LatencyMs` das respostas;
      - custo total e médio por pergunta;
      - iterações médias.
    - **Mais dados:** séries por dia ou semana (de segunda a domingo), satisfação por versão do
      prompt, os 10 últimos 👎 com comentário e uma tabela por ferramenta (chamadas, erros,
      duração média e satisfação das respostas que a usaram).
    - **Alertas:**
      - teto de custo: gasto do mês em Brasília ≥ `MonthlyCostCapUsd`;
      - taxa de erro: taxa do dia > `ErrorAlertThresholdPercent`, com pelo menos 5 perguntas no
        dia.
  - **Explorador de conversas:**
    - **Lista** (`GET /api/admin/assistant/messages`, política `AdminViewer`): respostas do
      assistente, inclusive de conversas excluídas.
      - Filtros combináveis: avaliação (`up`, `down`, `none`), status, ferramenta, usuário e
        período em datas de Brasília. `AssistantAdminMessageListValidator` valida os valores
        conhecidos, o id do usuário, o período e a página de 1 a 100.
      - Ordem: da mais recente para a mais antiga, com desempate pelo id, para a paginação ser
        estável.
      - Sem conteúdo: a projeção de `GetAnswersForAdminAsync` tira pergunta, resposta, tabelas,
        argumentos, resumo e comentário.
      - Usuário pelo id e pelo e-mail mascarado (`MaskEmail`: duas letras, `***` e o domínio).
    - **Detalhe** (`GET /api/admin/assistant/messages/{id}`, política `AdminOperator`):
      - mostra a pergunta (a última do usuário na conversa até a resposta), cada chamada de
        ferramenta (argumentos, resumo, duração e erro), a resposta, tokens, custo, modelo,
        versão do prompt e a avaliação;
      - id que não é de uma resposta → `404`;
      - toda abertura grava a auditoria `assistant/messages/view`, com o operador, o usuário dono
        (alvo) e o id da mensagem. Tentativas sem sucesso também, com o alvo `assistant`. O
        conteúdo nunca vai para a auditoria.
  - **Configurações e prompts:** `GET` e `PUT /api/admin/assistant/settings` (liga/desliga,
  modelo, cota diária, teto de custo mensal e limiar de alerta de erro; o `GET` traz também
  `availableModels`), `GET` e `POST /api/admin/assistant/prompts` (lista as versões do system
  prompt e cria a próxima, desativada) e `POST /api/admin/assistant/prompts/{version}/activate`
  (ativa a versão e desativa a anterior; versão inexistente → `404`). Leitura com a política
  `AdminViewer`; alteração só com `AdminAdmin`. O `PUT` é validado por
  `AssistantSettingsUpdateValidator` (modelo presente em `Assistant:Pricing`, cota de 1 a 50, teto
  maior que zero e até US$ 10.000, limiar de 1% a 100%) e a criação por
  `AssistantPromptCreateValidator` (conteúdo obrigatório até 20.000 caracteres, anotação até 500);
  inválido → `400`. Toda alteração grava auditoria com o alvo `assistant`
  (`assistant/settings/update` com o valor anterior e o novo, `assistant/prompts/create` com o
  tamanho do conteúdo e a versão criada, `assistant/prompts/activate` com a versão anterior e a
  nova); o conteúdo do prompt nunca vai para a auditoria. A API Operacional lê as configurações e o
  prompt ativo a cada pergunta, então a alteração vale na pergunta seguinte, sem reiniciar. A
  tabela `Assistant:Pricing` do `appsettings.json` do Backoffice deve ser igual à da API
  Operacional (um teste compara as duas).
- **CORS restrito** às origens de `ADMIN_PORTAL_ALLOWED_ORIGINS`.
- Edição de **documentos legais** (termos de uso e política de privacidade) em
  Markdown, renderizados com `Markdig`.

### 4.3 Worker Operacional — `src/Workers/MoneyManager.Worker.Operational`

Serviço de background (`IHostedService`) para tarefas agendadas; opera direto
sobre Application + Infrastructure. Cada worker tem um par
`*Worker` (agendador) + `*Processor` (lógica) e um `*ScheduleOptions`:

| Worker | Processo | Descrição |
|---|---|---|
| `ScheduledTransactionWorker` | `RecurringTransactions` | Lança transações recorrentes vencidas |
| `CreditCardInvoiceWorker` | `CreditCardInvoiceStatus` | Fecha faturas e atualiza status das invoices |
| `FinancialHealthSnapshotWorker` | `FinancialHealthSnapshot` | Gera snapshots mensais dos baldes de patrimônio (reserva/FIRE) |
| `BankSyncWorker` | `BankSync` | Sincroniza transações das conexões bancárias (Open Finance) |
| `SubscriptionExpirationWorker` | `SubscriptionExpiration` | Expira assinaturas vencidas |
| `AssistantRetentionWorker` | `AssistantRetention` | Apaga, uma vez por dia (04:00 de Brasília), as conversas do assistente sem mensagem há mais que `AssistantRetentionSchedule:RetentionMonths` meses (padrão 12) |
| `InvoiceImportWorker` | `InvoiceImport` | Processa a fila de importações de fatura de cartão por IA (`InvoiceImportProcessor` → `InvoiceImportProcessingService`); verifica a fila a cada 10 s e só registra execução quando há trabalho |
| `StatementImportWorker` | `StatementImport` | Processa a fila de importações de extrato de conta em PDF, imagens ou planilha por IA (`StatementImportProcessor` → `StatementImportProcessingService`); verifica a fila a cada 10 s e só registra execução quando há trabalho |
| `EmailOutboxWorker` | `EmailOutbox` | Envia os e-mails da fila `email_outbox` pelo provedor de `Email:Provider` (`EmailOutboxProcessor` → `EmailOutboxProcessingService`); verifica a fila a cada 15 s e só registra execução quando há trabalho |
| `InactivityNoticeWorker` | `InactivityNotices` | Uma vez por dia (10:00 de Brasília), enfileira os avisos de ausência para usuários inativos: lembrete aos 45 dias e aviso final aos 60, até 50 e-mails por execução (`InactivityNoticeProcessor` → `InactivityNoticeService`) |
| `InactiveAccountDeletionWorker` | `InactiveAccountDeletion` | Executa os pedidos de exclusão de contas inativas feitos pelo admin (`InactiveAccountDeletionProcessor` → `InactiveAccountDeletionProcessingService`), um por vez; verifica os pedidos a cada 15 s e só registra execução quando há trabalho |

Destaques:

- Schedule configurável por `appsettings.json` (`*ScheduleOptions`).
- **Fila de comandos** — o backoffice pode enfileirar `run-now` para execução
  imediata fora do horário agendado.
- Execuções registradas via `IProcessLogger` na coleção `worker_process_logs`.
- **`ITimeProvider`** (`SystemTimeProvider`) para testes sem depender de `DateTime.Now`.

**Retenção das conversas do assistente** (`AssistantRetentionWorker`, opções na seção
`AssistantRetentionSchedule`: horário, fuso e `RetentionMonths`, de 1 a 120, validado na subida):

- `AssistantRetentionProcessor` calcula o corte (agora menos `RetentionMonths` meses) e chama
  `IAssistantRetentionService` (Application), que apaga fisicamente, em lotes de 200, as conversas
  (inclusive as excluídas pelo usuário) cuja **última mensagem** é anterior ao corte, junto com as
  mensagens e as propostas (`assistant_pending_actions`) delas. Conversa com mensagem recente fica
  inteira, mesmo com mensagens antigas. Em cada lote, propostas e mensagens saem antes da conversa,
  então uma execução interrompida é concluída na seguinte.
- O registro em `worker_process_logs` leva só o prazo, o corte e as contagens.
- Aceita `run-now`, `pause` e `resume` pelo Backoffice, como os demais.

**Avisos de ausência para usuários inativos** (`InactivityNoticeWorker`, especificação 014; opções
na seção `InactivityNoticeSchedule`):

- Horário e fuso (`Hour` 10, `Minute` 0, `TimeZoneId` de Brasília, `LoopDelaySeconds` 60) e as
  regras: `ReminderDays` (45), `FinalNoticeDays` (60, maior que o do lembrete),
  `MinDaysBetweenNotices` (7), `DeletionGraceDays` (15) e `MaxEmailsPerRun` (50, até 1000). Valores
  fora da faixa ou fuso desconhecido impedem a subida do Worker, com a mensagem
  `InactivityNoticeSchedule:<campo> ...` (`InactivityNoticeScheduleOptionsValidation`).
- `InactivityNoticeProcessor` monta as regras (`InactivityNoticeSettings`) e chama
  `IInactivityNoticeService.ProcessAsync` com o instante atual. O registro em
  `worker_process_logs` leva só as regras e as contagens (`remindersQueued`, `finalNoticesQueued`,
  `pendingForNextRun`, `failures`); falhas ao enfileirar entram como aviso e voltam a ser
  candidatas na execução seguinte. Nunca registra e-mail, nome ou token.
- Roda uma vez por dia: na subida do Worker e a cada mudança de horário ou fuso pelo Backoffice, o
  horário vencido mais recente vira a referência sem rodar (`DailyRunTracker`), então mudar o
  horário não dispara uma execução antes do horário novo. A reserva no controle impede envio em
  dobro mesmo com `run-now` repetido.
- Aceita `run-now`, `pause` e `resume` pelo Backoffice; pausado, não envia e recusa o `run-now`.
- Os links dos e-mails usam `Email:WebBaseUrl` (login e página de desativação) e
  `Email:ApiBaseUrl` (cancelamento em um clique do `List-Unsubscribe`).

**Exclusão de contas inativas** (`InactiveAccountDeletionWorker`, especificação 015; opção
`PollIntervalSeconds` na seção `InactiveAccountDeletion`, padrão 15, de 1 a 3600, validada na subida):

- A exclusão roda no Worker, e não na API Backoffice, porque precisa do cliente do Banco MCP e da
  `Encryption:Key` para revogar o consentimento bancário (`AccountDeletionService`, registrado no
  Worker). O Backoffice só grava o pedido em `inactive_account_deletion_requests`.
- Cada ciclo (`InactiveAccountDeletionProcessingService`, na Application): devolve para `Pending`
  os pedidos presos em `Processing` há mais de 10 minutos (com 3 execuções interrompidas, o pedido
  falha com `ExecucaoInterrompida`) e reserva atomicamente (`FindOneAndUpdate`) até 5 pedidos, um
  por vez, do mais antigo para o mais novo. Esses limites ficam no código
  (`InactiveAccountDeletionProcessingSettings`).
- Por pedido:
  - confere de novo a regra com `InactiveAccountDeletionCheck.LoadAsync` (a mesma do detalhe no
    Backoffice); conta que deixou de ser elegível (voltou a acessar, virou premium, já foi
    excluída, prazo não terminado) → `Cancelled` com o código da regra em `cancelReason`, sem
    enviar nem apagar nada;
  - enfileira o e-mail `InactiveAccountDeleted` **sem `userId`** (só o endereço, para não ser
    apagado com a conta; `{{nome}}` e `{{link}}` = `Email:WebBaseUrl` + `/register`) e grava
    `deletedEmailQueuedAt` no pedido. O e-mail sai uma vez por ciclo de inatividade: não sai de
    novo na execução retomada nem em um novo pedido feito depois de uma falha, quando outro pedido
    do usuário já o enfileirou depois do aviso final do ciclo atual. Falha ao enfileirar → o
    pedido falha antes de apagar;
  - apaga a conta com `DeleteUserAccountAsAdminAsync` e conclui o pedido (`Completed`) com
    `deletedCounts` por coleção e `totalDeleted`. Usuário apagado entre a verificação e a exclusão
    → `Cancelled` com `UserNotFound`. Qualquer outro erro → `Failed`, só com o tipo da exceção
    em `errorType`; o usuário não é apagado e um novo pedido conclui a exclusão.
- O registro em `worker_process_logs` leva os IDs do pedido e do usuário, o admin, o resultado e
  as contagens; nunca e-mail, nome ou motivo. Os logs levam só IDs, códigos e contagens.
- Aceita `run-now`, `pause` e `resume` pelo Backoffice; pausado, não executa pedidos.
- Coleção `inactive_account_deletion_requests`: índice único parcial `userId_active_unique` em
  `userId` sobre `isActive: true` (verdadeiro só em `Pending` e `Processing`), que impede dois
  pedidos ativos para o mesmo usuário (`TryCreateAsync` devolve falso); depois de `Completed`,
  `Cancelled` ou `Failed`, um novo pedido é aceito. Índices também em `status + requestedAt`
  (reserva) e `userId + requestedAt`. Criados pela API Operacional na subida, como os demais.

**Importação de fatura de cartão** (`InvoiceImportWorker`, opções na seção `InvoiceImport`):

- Cada ciclo: recupera jobs presos em `Processing` há mais de `StuckAfterMinutes`
  (25; voltam para `Queued` contando tentativa), expira jobs `Queued` há mais de
  `QueuedExpirationHours` (24) com "Os arquivos da fatura expiraram. Envie a fatura
  novamente." e reserva atomicamente até `MaxJobsPerCycle` jobs
  (`ClaimNextQueuedAsync`).
- Por job: confere o cartão (do usuário, não excluído e **não sincronizado pelo Open
  Finance** — `CreditCardImportEligibilityService`), lê os arquivos (ausentes → falha
  de arquivos expirados, sem chamar a IA), chama `IInvoiceDocumentAnalysisService`
  (`AnthropicInvoiceDocumentAnalysisService`, pelo cliente do SDK de `AddAnthropicClient`, 10 min)
  com limite `JobTimeoutMinutes` (20, sempre menor que o tempo de job preso) e monta a
  revisão com `InvoiceImportReviewService`.
- Conferência e releitura (`InvoiceImportReconciliation`): cada leitura é conferida —
  soma dos lançamentos de cada titular × `PrintedTotalAmount` e soma geral (estornos
  negativos) × `PeriodTotalAmount`, tolerância R$ 0,01. Com divergência, relê com o
  modelo padrão até `DefaultModelReads` (3) leituras e depois faz uma leitura com
  `FallbackModel` (`claude-sonnet-5-5`); vale a primeira que conferir. Sem nenhuma,
  usa a de menor divergência (soma dos módulos das diferenças) com alertas não
  bloqueantes `HolderTotalMismatch` (por titular) e `PeriodTotalMismatch`. Documento
  sem totais impressos: uma leitura, sem conferência. Revisão que falha por mês não
  identificado ou sem lançamentos conta como leitura divergente (relê); as demais
  falhas (ex.: fatura aberta) encerram o job. Releitura não conta em `Attempts`; erro
  definitivo da IA encerra o job; erro temporário ou tempo esgotado depois de uma
  leitura válida seguem com a melhor leitura (sem nenhuma, falha temporária). O
  `ProcessLogger` registra cada leitura ("Fatura lida pela IA": número, modelo,
  contagens, conferência e divergência total), sem nomes nem conteúdo.
- Revisão (`InvoiceImportReviewService` + `InvoiceImportDuplicateDetector`):
  fatura "aberta"/"parcial" ou com fechamento depois de hoje → `Failed`, exceto no OFX
  (`InvoiceDocumentAnalysisResultDto.IsOfx`, especificação 016): o
  `InvoiceImportOfxConverter` transforma o OFX de cartão no mesmo modelo da IA (valor negativo →
  compra; positivo que começa por "Pagamento"/"Pagto"/"Pgto" → ignorado; demais positivos →
  estorno; zero → item bloqueado; "Parcela X/N", "Parcela X de N" ou "X/N" no fim da descrição →
  parcela, retirada da descrição; sem titular, dígitos do cartão nem dica de categoria), e a
  revisão aceita fechamento calculado depois de hoje com o alerta informativo `InvoiceNotClosed`
  (itens posteriores a hoje continuam bloqueados) e sempre acrescenta a nota informativa
  `HolderNotInformed` sobre cartões adicionais; sem
  fechamento no documento ele é calculado pelo `ClosingDay` (alerta informativo);
  datas sem ano assumem o ano corrente (ano anterior se caírem depois do fechamento);
  item marcado com `DatedAtClosing` (repasse de IOF de um bloco) recebe a data de fechamento;
  cada titular guarda `PrintedTotalAmount`, a soma dos subtotais impressos dos seus blocos
  (nomes cortados incluídos; null se algum bloco não imprime subtotal), e o documento guarda
  `PeriodTotalAmount` (total dos lançamentos do período), bases da conferência;
  a IA devolve datas numéricas na ordem brasileira (`DD/MM/AAAA` ou `DD/MM`), mas o
  parser também aceita o mês por nome ou abreviação em português/inglês (`16 NOV 2026`,
  `09 OUT`, como na fatura Nubank); o Worker registra no `ProcessLogger` o passo
  "Fatura lida pela IA" só com contagens (itens, itens sem data/valor, presença de
  fechamento/vencimento/total, pendências), sem conteúdo do documento; se o vencimento
  não cair de 1 a 45 dias após o fechamento, a revisão tenta inverter dia e mês de uma
  ou das duas datas e, achando um par coerente, usa-o com alerta informativo
  `DocumentDateCorrected`; categoria de cada item: a IA escolhe entre as categorias de
  despesa ativas do usuário (bloco `<categories>` após o documento; sem nenhuma, a lista
  padrão de despesas do `DefaultCategorySeed`) e a revisão usa primeiro o histórico — a
  categoria da compra de cartão mais recente do usuário com a mesma descrição comparável
  (`NormalizeDescription`) — e, sem histórico, a sugestão da IA casada por nome; itens com data futura, compra à vista/1ª parcela com mais de 60 dias, valor zero ou
  descrição/data vazia ficam bloqueados; fechamento/vencimento divergente do cadastro
  do cartão gera alerta (até 3 dias informativo, acima bloqueante); titulares
  agrupados por nome normalizado e prefixo, com pré-seleção (última importação
  confirmada do cartão → nome do usuário → titular único); prints sobrepostos
  unificados; fingerprint por item (`ImportFingerprint`) para reimportação; duplicados
  com transações existentes por correspondência um-para-um (valor, data ±1 dia,
  descrição como desempate); parcelas 1/N e X/N classificadas como já cadastradas ou
  "parcelamento anterior não cadastrado".
- Sucesso → `AwaitingReview`; falha de regra ou definitiva da IA → `Failed` com
  mensagem amigável; falha temporária (rede, 429, 5xx, tempo esgotado) → volta para
  `Queued` até `MaxAttempts` (3). Os arquivos são apagados ao fim (sucesso ou falha
  definitiva) e mantidos em falha temporária. Desligamento do host devolve o job à
  fila sem contar tentativa.
- O usuário é avisado pelo Web (indicador no header e toast), que acompanha o status
  do job; o Worker não envia notificação. Logs sem conteúdo do documento, nomes de
  titulares ou base64.

**Importação de extrato de conta** (`StatementImportWorker`, opções na seção `StatementImport`,
mesmos padrões da fatura; especificação 011):

- Só PDF, imagens e planilha passam pelo Worker (o OFX é lido na API). Cada ciclo recupera jobs
  presos em `Processing` há mais de `StuckAfterMinutes` (voltam para `Queued` contando tentativa,
  ou `Failed` sem arquivos ou no limite de tentativas), expira jobs `Queued` há mais de
  `QueuedExpirationHours` com "Os arquivos do extrato expiraram. Envie o extrato novamente." e
  reserva atomicamente até `MaxJobsPerCycle` jobs (`StatementImportProcessor` →
  `StatementImportProcessingService`).
- Por job, antes da IA: a conta precisa ser do usuário, não excluída e de tipo aceito, e **não
  sincronizada pelo Open Finance** (`AccountStatementImportEligibilityService`); arquivos ausentes
  → falha de arquivos expirados. Nesses casos o job vai para `Failed` sem chamar a IA.
- Leitura por `IStatementDocumentAnalysisService` com as categorias de receita e de despesa do
  usuário (sem nenhuma de um tipo, a lista padrão desse tipo) e limite `JobTimeoutMinutes`.
  Conferência de saldos: com saldo inicial e final, confere
  `saldo inicial + créditos − débitos = saldo final` (tolerância R$ 0,01); divergência relê com o
  modelo padrão até `DefaultModelReads` (3) leituras e depois uma com `FallbackModel`; vale a
  primeira que conferir ou a de menor divergência, com alerta geral não bloqueante
  `BalanceMismatch`. Sem os dois saldos, uma leitura só. Leitura sem lançamentos é relida; sem
  nenhuma leitura com lançamentos → `Failed` ("Nenhum lançamento foi encontrado no extrato…").
  Releitura não conta em `Attempts`; erro temporário ou tempo esgotado depois de uma leitura
  válida seguem com a melhor leitura.
- Itens: datas sem ano usam o ano do fim do período (recuando um ano se passarem dele, extrato que
  vira o ano), ou do início, ou o de hoje (recuando se ficarem no futuro); valor sempre positivo;
  descrição até 500 caracteres; confiança abaixo de 0,5 → `LowConfidence` (informativo);
  planilha: item cujo valor ou data não está na linha citada → `NotFoundInSpreadsheet`
  (bloqueante, mesma conferência da fatura) e células cortadas → alerta `CellTruncated`;
  pendências da IA → alertas `UnreadableContent`. Depois, a sugestão de categoria e o
  `StatementImportReviewService` (regras, fingerprint, comparação com a conta, seleção e período
  já importado), como no OFX.
- Sucesso → `AwaitingReview`; falha definitiva → `Failed` com a mensagem amigável; falha
  temporária → `Queued` até `MaxAttempts`. Arquivos apagados ao fim (sucesso ou falha) e mantidos
  em falha temporária; desligamento do host devolve o job à fila sem contar tentativa. Logs só com
  contagens e presença de campos, sem conteúdo, descrições, valores, saldos ou dados bancários.

**Fila de e-mails** (`EmailOutboxWorker`, especificação 013; opções do processamento na seção
`EmailOutbox` e do provedor na seção `Email`):

- A API nunca envia e-mail: grava um item pendente em `email_outbox` pelo `IEmailOutboxService`
  (tipo, usuário, destinatário, valores dos placeholders permitidos para o tipo, com o nome em
  minúsculas, e cabeçalhos extras opcionais, como o `List-Unsubscribe` dos lembretes de ausência).
  Só o Worker fala com o provedor.
- Cada ciclo: itens em `Sending` há mais de `StuckAfterMinutes` (10) voltam para `Pending` ou, se
  já usaram `MaxAttempts` tentativas, viram `Failed`; depois reserva atomicamente até
  `MaxItemsPerCycle` (20) itens `Pending` com `NextAttemptAt` vencido (`ClaimNextDueAsync`, um
  item por vez, somando a tentativa), então dois Workers nunca enviam o mesmo item.
- Por item: monta assunto, HTML e texto com o template atual de `email_templates` (editado no
  Backoffice) ou, se não houver ou estiver incompleto, o padrão do `EmailTemplateCatalog`
  (`EmailRenderer`: valores escapados no HTML, cabeçalho e rodapé fixos) e envia pelo
  `IEmailSender`. Enviado → `Sent`, com `SentAt`; recusa definitiva do provedor (4xx exceto 429) →
  `Failed` na hora; erro temporário (rede, tempo esgotado, 429, 5xx) → volta para `Pending` com
  espera de 1, 5, 15 e 60 minutos (depois, 60) até `MaxAttempts` (5), quando vira `Failed`. Os
  cabeçalhos extras do item vão no campo `headers` do Resend; o provedor `Log` registra só os nomes
  deles. Ao enviar ou falhar de vez, os valores dos placeholders e os cabeçalhos (que podem conter
  link com token) são apagados do item. Item sem `userId` (ausente, nulo ou vazio: envio de teste
  dos templates e e-mail de conta excluída por inatividade, que não são apagados com a conta) perde
  também o `toEmail`, no mesmo update (pipeline com `$cond` em `BuildSentUpdate` e
  `BuildFailedUpdate`, também na liberação dos presos que esgotaram as tentativas). Desligamento do
  host devolve o item à fila sem contar a tentativa.
- O MongoDB apaga cada item 30 dias após a criação (índice TTL `createdAt_ttl`). A coleção está em
  `UserDataCollections` (exclusão de conta e limpeza de órfãos).
- Logs e `worker_process_logs` só com tipo, ID do item, ID do usuário, tentativas e motivo (ex.:
  "Resend respondeu 503") — nunca endereço, token, assunto ou conteúdo.
- Aceita `run-now`, `pause` e `resume` pelo Backoffice, como os demais.

### 4.4 Frontend Web — `src/Frontends/MoneyManager.Web`

Interface principal do usuário final (Next.js 16 / React 19). Organização em
`src/app` (App Router, com grupos `(auth)` e `(dashboard)`, além das páginas
legais), `src/components` (por feature: `transactions`, `accounts`, `budgets`,
`credit-cards`, `financial-health`, `bank-connections`, `bancos-e-contas`,
`receipts`, `recurring`, `reports`, `dashboard`, `charts`, `lgpd`, `assistant`, `ui`, `shared`,
`layout`), `src/hooks`,
`src/lib` (`api-client`, `api-errors`, `validators`, `assistant-stream`, `assistant-display`,
utilitários de privacidade de valores), `src/stores` (Zustand: `auth-store`, `ui-store`,
`settings-store`, `money-privacy-store`, `breadcrumb-store`, `assistant-store`), `src/i18n`,
`src/config`, `src/types`.

Padrões: React Query para dados do servidor, Zustand para estado de UI,
react-hook-form + zod para formulários, Tailwind 4 para estilo.

**Configurações** (`/settings`): preferências financeiras e aparência salvas por
`PUT /api/settings` (`useUpdateSettings`) e o cartão **E-mails**, com o interruptor dos lembretes de
ausência (especificação 014). O interruptor usa `useUpdateInactivityReminders`
(`PUT /api/settings/inactivity-reminders`): muda na hora e volta ao valor anterior se a API recusar.

**Assistente financeiro** (especificação 009): `AssistantLauncher`, montado no layout
`(dashboard)`, mostra um botão fixo (no celular, acima do botão de novo lançamento; no desktop,
no canto inferior direito) só para premium ativo com o assistente ligado (`GET /api/assistant/quota`).
O painel lateral (`Sheet`) reabre na última conversa vista e mostra, conforme a cota:
indisponibilidade (desligado ou teto de custo), a tela de consentimento (aceite com
`POST /api/assistant/consent`), as sugestões prontas e a conversa. A pergunta é enviada em
streaming SSE (`lib/assistant-stream.ts` e `useAssistantChat`): o texto aparece aos poucos, cada
ferramenta mostra o rótulo enquanto roda, as tabelas vêm do evento `tool_end` (valores em dinheiro
respeitam o modo de ocultar valores) e a fonte ("Baseado em N transações de outubro") leva a
`/transactions` com `startDate`, `endDate`, `categoryId`, `accountId`, `type` e `tab`, sem link
quando o filtro foi texto livre. Cota esgotada mostra o horário de renovação; com uma pergunta em
andamento o envio fica bloqueado; erro no meio do stream mantém o texto já recebido e mostra o erro.
O aviso "O assistente pode errar. Confira valores importantes." fica fixo no rodapé do painel.
No cabeçalho, "Nova conversa" limpa o painel (e cancela a resposta em andamento) e "Conversas" mostra
a lista paginada (`GET /api/assistant/conversations`, 20 por vez): abrir uma conversa busca
`GET /api/assistant/conversations/{id}/messages` e monta textos, tabelas e fontes como na primeira
exibição (respostas com erro ou tempo esgotado mostram só a mensagem de erro gravada); a próxima
pergunta continua nessa conversa. Quando o assistente propõe trocar a categoria de uma transação
(evento `pending_action`), a resposta mostra o cartão `AssistantActionCard`: descrição, data, valor
(respeitando o modo de ocultar valores), parcelas, categoria de antes e de depois e os botões
Confirmar e Cancelar (`useConfirmAssistantAction` e `useCancelAssistantAction`), desabilitados
durante o envio. Depois da decisão o cartão mostra a situação (aplicada, cancelada ou expirada,
também ao reabrir a conversa); passado o prazo, vira expirado na tela; se a API recusar (`404` ou
`409`), mostra o motivo. Confirmar recarrega transações, cartões, painel e relatórios. Renomear (`PATCH`) e excluir (`DELETE`, com confirmação) atualizam
a lista sem recarregar; excluir a conversa aberta leva o painel a uma conversa nova. Cada resposta
com id tem 👍/👎 (`POST /api/assistant/messages/{id}/feedback`): o 👎 é gravado no clique e abre os
motivos rápidos e o comentário, ambos opcionais; a avaliação pode ser trocada e aparece marcada ao
reabrir a conversa.

### 4.5 Portal de Administração — `src/Frontends/MoneyManager.Backoffice`

Portal leve para operadores (Next.js 16 / React 19). Estrutura em `src/app` com
grupo `(secure)`, `login` e rotas `api` (`login`, `logout` e o proxy
`api/proxy/[...path]`). Páginas: Overview (saúde do sistema), Jobs (status e
disparo manual de workers), Auditoria, Documentos (editor Markdown), Erros e
latência, Manutenção financeira (inclui a seção "Dados órfãos de contas excluídas": simulação
obrigatória com o mesmo motivo antes de habilitar a exclusão, confirmação com o total e
recomendação de backup), E-mails (templates), Assinaturas, Uso dos usuários e Assistente.

- **E-mails** (`/email-templates`): lista dos templates com tipo, assunto, situação (padrão ou
  editado), última alteração e quem alterou. A edição (`/email-templates/[type]`) tem o assunto, os
  placeholders permitidos do tipo (os obrigatórios destacados; o clique insere no cursor) e o corpo
  em Markdown, com pré-visualização automática pela API (dados de exemplo; HTML num `iframe` com
  `sandbox` vazio, sem scripts, e texto puro em abas). Erros de validação do salvar aparecem ao lado
  do formulário, sem perder o texto; a página avisa de alterações não salvas. O envio de teste pede
  o endereço e usa o template salvo. Como o papel não fica visível no navegador (token em cookie
  `httpOnly`), salvar e enviar teste ficam disponíveis e o `403` vira "Somente Admin".

- **Uso dos usuários** (`/user-activity`): cartões com o resumo da API, filtro por faixa (aplicado
  ao trocar a opção), busca por nome ou e-mail e paginação, que voltam para a primeira página ao
  mudar o filtro. A tabela mostra nome, e-mail, cadastro, plano, logins, dias ativos, último login,
  último acesso (com hora, em Brasília), dias sem acesso — colorido pela faixa, com os mesmos
  limites da API a partir do momento da consulta — e plataforma. Usuário sem presença ocupa as
  colunas de uso com "Sem registro desde DD/MM/AAAA" (`noRecordSince`) ou "Sem registro", em
  destaque neutro, diferente do de inatividade. Avisos de ausência (especificação 014): colunas
  "Lembrete" e "Aviso final" (data e hora do ciclo atual), com "—" quando não houver; quem
  desativou os lembretes tem "Desativados em DD/MM/AAAA" na coluna do lembrete. A faixa "Aviso final
  enviado" (`finalNoticeSent`) lista só quem recebeu o aviso final do ciclo atual, ordenado pela data
  de exclusão. Exclusão de contas inativas (especificação 015): a coluna "Exclusão" mostra a
  situação (`deletionEligibility`) com o motivo em português — "Pode ser excluída" (prazo terminou
  em DD/MM/AAAA), "Aguardando prazo" (prazo termina em DD/MM/AAAA) ou "Não pode" (premium em
  vigor, voltou a acessar após o aviso final, aviso final não enviado), datas em Brasília — e o
  botão "Ver dados", que abre um detalhe em modal. O detalhe só chama
  `GET /api/admin/user-activity/{userId}/deletion-info` ao abrir: situação atual, conexões bancárias
  ativas, total e documentos por coleção; erro de carregamento com "Tentar novamente" (`404` vira
  "Usuário não encontrado"). O nome fica fixo ao rolar a tabela na horizontal em telas menores.
  No detalhe, "Excluir conta" fica desabilitado, com o motivo, para conta não elegível ou com
  exclusão em andamento; depois de uma falha vira "Pedir a exclusão de novo". A confirmação avisa
  que a ação é irreversível, mostra o total de documentos e a conexão bancária e só envia
  `POST /api/admin/user-activity/{userId}/inactive-deletion` com o e-mail digitado igual ao do
  usuário (sem diferenciar maiúsculas) e o motivo de 10 a 500 caracteres; os erros da API aparecem
  na janela, e o `403` vira "Somente Admin". A linha mostra o pedido mais recente
  (`deletionRequestStatus`): "Exclusão em andamento" (no lugar da situação), "Falha na exclusão"
  com o tipo do erro, "Exclusão cancelada" com o motivo da regra ou "Exclusão concluída". Depois do
  pedido a lista é recarregada, e enquanto houver exclusão em andamento na página ela se atualiza
  a cada 10 s, até a conta sumir da lista.

- **Assistente → Dashboard** (`/assistant`):
  - filtro de 7, 30 ou 90 dias ou personalizado, em datas de Brasília, agrupado por dia ou semana;
  - KPIs com a variação em relação ao período anterior;
  - alertas de teto de custo e de taxa de erro;
  - gráficos com **recharts**, carregados só nesta página: perguntas com usuários ativos,
    satisfação por dia e por versão do prompt, custo;
  - tabela por ferramenta e últimos 👎 com comentário, com link para o detalhe.
- **Assistente → Conversas** (`/assistant/conversations`):
  - lista com filtros (avaliação, status, ferramenta, ID do usuário e período) e paginação;
  - clicar no usuário filtra as respostas dele;
  - o detalhe (`/assistant/conversations/[id]`) exige Operator e avisa que a abertura fica na
    auditoria. Para Viewer, a tela explica o `403`.
- **Assistente → Configurações** (`/assistant/settings`): liga/desliga, modelo, cota, teto e
  limiar; lista, criação e ativação de versões do prompt. Autenticação com JWT de sessão curta
(~15 min) e sem dependências de componentes de UI externos.

---

## 5. Bibliotecas de suporte

### `MoneyManager.Domain`
Camada de domínio sem dependências externas de infraestrutura. Contém
`Entities/`, `Enums/`, `Interfaces/` (contratos de repositório e serviços),
`Exceptions/` e `Seeds/`. As entidades são classes de dados com propriedades
públicas (`{ get; set; }`) mapeadas por atributos `Bson*`; as regras de negócio
ficam nos services da Application.

### `MoneyManager.Application`
Services (um por feature, com a interface no mesmo arquivo), DTOs em
`DTOs/Request` e `DTOs/Response` e Validators FluentValidation. Também abriga
serviços sem dependência de infraestrutura, como
`TokenBlacklistService`, e as interfaces `IPaymentGateway`/`IEncryptionService`.
A revisão da importação de extrato (especificação 011; usada pelo `AccountStatementImportService`) fica em
`StatementImportReviewService` (`IStatementImportReviewService`, registrado na API Operacional),
`StatementImportMatcher` e `StatementImportText`:
- regras de item: data obrigatória, nada depois de hoje e nada antes de hoje − 93 dias
  (`MaxDaysInPast`), valor maior que zero e descrição preenchida; esses alertas e
  `NotFoundInSpreadsheet` bloqueiam e desmarcam o item;
- fingerprint por item: conta + `FITID` quando houver, senão conta + data + valor + direção +
  descrição + ordinal; o item mantém o fingerprint da leitura mesmo editado;
- comparação com as transações da conta, de qualquer status e origem, no intervalo das datas
  dos itens ±1 dia, mais as que já têm o fingerprint de algum item. É uma correspondência
  um-para-um em ordem de força:
  - **já importada:** fingerprint gravado na conta;
  - **já cadastrada:** mesmo valor, mesma direção, mesma data e descrição semelhante;
  - **possível duplicada:** mesmo valor e direção, data a até 1 dia ou descrição diferente;
- direção pelo efeito no saldo do `TransactionService`: a receita da conta e a transferência que
  entra nela (`ToAccountId`) são crédito; o resto da conta é débito, inclusive o pagamento de
  fatura e a transferência que sai;
- itens já cadastrados ou já importados são somente leitura (`IsReadOnly`); possíveis duplicados
  e bloqueados vêm desmarcados;
- descrição semelhante: igual, contida como palavras inteiras ou com palavra significativa em
  comum. Palavra significativa tem 3 ou mais letras, não é número e não está na lista de termos
  genéricos de extrato (`GenericTerms`: PIX, TED, ENVIADO, PAGTO, LTDA…). O sufixo
  " (Recorrente)" é ignorado. Sem palavra significativa dos dois lados, só a igualdade conta;
- alerta geral informativo `PeriodAlreadyImported` quando há importação confirmada da conta
  com período sobreposto;
- saldo da conta na data do saldo final do extrato (ou no fim do período): saldo atual menos o
  efeito das transações com data posterior; sem saldo final no extrato, não há comparação.

As regras podem ser reaplicadas sobre o mesmo job, como na confirmação, sem acumular alertas.
O envio de e-mail (especificação 013) fica em `Services/Email/`: `IEmailSender` (contrato do
provedor, com `EmailMessage` e `EmailSendResult` — enviado, falha temporária ou definitiva),
`EmailOptions` (seção `Email`: provedor `Log` ou `Resend`, chave do Resend, remetente, URL base do
Web e `ApiBaseUrl` — URL pública da API Operacional, usada no cancelamento em um clique dos lembretes
de ausência —, com `GetValidationErrors`), `EmailTemplateCatalog` (por `EmailType`: placeholders
permitidos e obrigatórios — `{{nome}}`, `{{link}}`, `{{validade}}`, `{{email}}`, `{{diasSemAcesso}}`,
`{{linkDescadastro}}` e `{{dataExclusao}}` —, assunto e corpo padrão em Markdown, HTML e texto, dados
de exemplo, o layout fixo e `ContentOrDefault`, que escolhe entre o template gravado e o padrão; os
lembretes de ausência exigem `{{linkDescadastro}}` e o aviso final exige `{{dataExclusao}}` e não
aceita `{{linkDescadastro}}`; o aviso de conta excluída por inatividade, `InactiveAccountDeleted`
da especificação 015, aceita só `{{nome}}` e `{{link}}`, obrigatório, com o link do cadastro
`/register` do Web), `EmailRenderer` (substituição em uma passada, sem diferenciar
maiúsculas no nome do placeholder; no HTML os valores são escapados, mantendo acentos), `EmailTemplateMarkdown` (`EmailTemplateDraft` e a proteção dos
placeholders na conversão do Markdown feita pelo Backoffice) e `EmailAddressMask` (endereço
mascarado para a auditoria). Fora da pasta ficam `EmailOutboxService`
(`IEmailOutboxService.EnqueueAsync`, entrada da fila, com uma sobrecarga que aceita cabeçalhos
extras do e-mail — nome com letras, números e hífen, valor sem quebra de linha), `EmailOutboxProcessingService`
(processamento da fila pelo Worker) e `EmailTemplateAdminService` (lista, edição,
pré-visualização, envio de teste e criação dos padrões dos templates, usado pelo Backoffice).
`Services/Email/EmailSendLimits` calcula o tempo de espera dos envios pedidos pelo usuário (1 a
cada 3 minutos e 5 em 24 horas). A confirmação de e-mail usa `UserTokenService` (emissão, busca
pelo hash, consumo atômico e invalidação dos tokens de `user_tokens`) e `EmailConfirmationService`
(prazo, envio no cadastro e na troca de e-mail, reenvio com limites e confirmação pelo link); a
recuperação de senha usa `UserTokenService` e `PasswordResetService` (pedido do link com resposta e
tempo iguais e redefinição pelo token). As regras de senha nova (cadastro, troca no perfil e
redefinição) ficam em `Validators/PasswordRules` (`MustBeStrongPassword`).
Os avisos de ausência para usuários inativos (especificação 014) usam três peças:
- `InactivityNoticeSettings` — dias do lembrete (45), do aviso final (60), intervalo mínimo entre
  os dois (7), prazo para a exclusão após o aviso (15) e limite de e-mails por execução (50), com
  `GetValidationErrors`.
- `InactivityNoticePolicy` — regra pura, em um lugar só. `Decide` devolve `Reminder`,
  `FinalNotice` ou `None` a partir da referência de inatividade, do controle gravado, da preferência
  e das configurações. `BuildQuery` dá os limites de data que o repositório aplica com as mesmas
  comparações. Os marcos contam tempo corrido (45 dias = referência até agora − 45 dias). O aviso
  final exige, se houve lembrete no ciclo, pelo menos o intervalo mínimo desde ele; sem lembrete,
  vai direto só para quem desativou os lembretes, e quem tem lembretes ativos recebe primeiro o
  lembrete.
- `InactivityNoticeService.ProcessAsync(settings, now)` — busca os candidatos até o limite,
  confirma o tipo pela policy, reserva o envio no controle e só então enfileira o e-mail. No
  lembrete, emite o token de desativação e envia os cabeçalhos `List-Unsubscribe`. Devolve as
  contagens (lembretes, avisos finais, pendentes para a próxima execução e falhas).

Não há transação: a reserva vem antes da fila e é desfeita se o enfileiramento falhar, e a reserva
perdida para outra execução não enfileira nada. Os links usam `{Email:WebBaseUrl}/login` e a página
de desativação; `{{dataExclusao}}` usa `dd/MM/aaaa` no dia de Brasília. Logs só com o ID do usuário.
Quem chama o serviço é o `InactivityNoticeWorker`, uma vez por dia.
O assistente financeiro (especificação 009, em construção e desligado por padrão) fica em
`Services/Assistant/`: `AssistantOptions` (seção `Assistant` da configuração: limites técnicos
do loop e tabela de preços por modelo em dólares por milhão de tokens) e
`AssistantCostCalculator` (custo de uma resposta a partir dos tokens de entrada, saída, escrita e
leitura de cache; devolve nulo para modelo sem preço), `AssistantAccessService` (cota diária, teto
de custo mensal, consentimento e liberação de pergunta presa) e `AssistantCalendar` (janelas de dia
e mês no calendário de Brasília, em UTC). As ferramentas que o modelo chama seguem o
contrato `IAssistantTool` (base `AssistantTool<TArgs>`, que valida os argumentos e devolve erro ao
modelo em vez de lançar exceção) e são reunidas pelo `ToolRegistry`; ficam em `Tools/`:
`buscar_transacoes` (`SearchTransactionsTool`), `resumo_por_categoria` (`CategorySummaryTool`),
`saldo_contas` (`AccountBalancesTool`), `comparar_periodos` (`ComparePeriodsTool`: dois períodos com o
cálculo de `resumo_por_categoria`, totais, diferença absoluta e percentual, no geral e por categoria),
`fatura_cartao` (`CardInvoiceTool`: fatura aberta ou de um mês de cada cartão, por nome ou parte do
nome, lida direto do repositório, sem criar fatura nem atualizar status), `listar_categorias`
(`ListCategoriesTool`: categorias ativas com id e tipo), `detectar_recorrencias`
(`DetectRecurrencesTool`: lançamentos com a mesma descrição normalizada em todos os últimos N meses
completos, de 2 a 12, padrão 3, com valor a até 10% da mediana; parcelas ficam de fora) e a
ferramenta de escrita de uma transação, `propor_recategorizacao` (`ProposeRecategorizationTool`: recebe o id da
transação, devolvido por `buscar_transacoes`, e o da categoria, devolvido por `listar_categorias`;
confere dono, compatibilidade e se a transação pode ser editada, pelas regras de
`AssistantRecategorization`, e grava só a proposta pendente, sem tocar na transação). Uma
resposta propõe no máximo `Assistant:MaxRecategorizationsPerAnswer` transações (padrão 18),
controladas pelo `AssistantProposalBudget` que o loop cria a cada pergunta e entrega às ferramentas
no `ToolContext`: só a proposta criada consome o teto, e, depois dele, a ferramenta responde
`not_allowed` pedindo ao modelo que avise o usuário quantas transações ficaram de fora.
`propor_recategorizacoes` (`ProposeRecategorizationsTool`, especificação 010) propõe várias de uma
vez: recebe grupos (`novaCategoriaId` + `transacaoIds`, no máximo 50 transações), confere cada
transação pelas mesmas regras, deixa as inválidas fora do lote com o motivo devolvido ao modelo,
mantém um item por compra de cartão (a busca lista uma linha por parcela; as outras parcelas da
mesma compra são descartadas e só contadas para o modelo, porque a troca vale para todas), inclui
só as que cabem no teto da resposta (o resto é informado ao modelo para o aviso) e grava
uma única proposta `RecategorizeBatch`, exibida no Web como um cartão com a lista e seleção por
linha. As descrições das duas ferramentas indicam uma para uma transação (uma compra parcelada conta
como uma) e a outra para duas ou mais. A confirmação e o cancelamento ficam
em `AssistantActionService`; o DTO da proposta (`AssistantPendingActionResponseDto`) traz os itens
do lote em `Items`, vazio na proposta individual. O loop do agente fica em `AssistantService` e fala com o modelo pelo contrato `ILlmClient` (`StreamAsync`, com `LlmRequest`/`LlmResponse` e um retorno de chamada para cada trecho de texto, sem tipos do SDK; falha final do provedor vira `LlmException` com `ErrorCode`), implementado na Infrastructure por `AnthropicLlmClient`, que usa `CreateStreaming` e monta a resposta pelos eventos (texto, raciocínio com assinatura, argumentos de ferramenta em partes, motivo de parada e tokens): cache de prompt na última ferramenta, no prompt estável e automático no histórico; contexto do dia (data e fuso `America/Sao_Paulo`) enviado depois do ponto de cache; raciocínio adaptativo com esforço `low`. As somas usam `AssistantLedger`, com as mesmas regras de
`ReportEntryBuilder` da página de Relatórios (competência, sem transferências entre contas
próprias nem pagamento de fatura). Os validators dos argumentos ficam em `Validators/`.
Expõe `InternalsVisibleTo` para o projeto de testes.

### `MoneyManager.Infrastructure`
Implementações concretas: `Data/` (`MongoContext`, `MongoSettings`, `Migrations/`
com `MigrationRunner` e migrations versionadas — `20261201_01_AssistantDefaults` cria as
configurações do assistente, desligado, e a versão 1 do system prompt, sem sobrescrever o que já
existir), `Repositories/`, `Security/`
(`TokenService`), `Services/` (`AesEncryptionService`, `BankMcpClient`,
`EfiBankPaymentGateway`, `AI/AnthropicReceiptAnalysisService`,
`AI/AnthropicInvoiceDocumentAnalysisService`, `AI/AnthropicStatementDocumentAnalysisService`,
`AI/AnthropicServiceCollectionExtensions` —
`AddAnthropicClient(timeout)`, ponto único de registro do cliente do SDK da Anthropic
(`IAnthropicClient`) e da configuração tratada `AnthropicSettings`: chave sem placeholder,
modelo de `Anthropic:Model` com padrão `claude-haiku-5-5` e `IsConfigured`; e
`AddAnthropicAssistantLlmClient(maxRetries, timeout)`, que registra o `ILlmClient` do assistente,
`AI/AnthropicLlmClient`, sobre um cliente do SDK próprio com novas tentativas;
`AI/AnthropicStatementDocumentAnalysisService` — `IStatementDocumentAnalysisService`, leitura por IA
de extrato de conta em PDF, imagens ou texto de planilha (especificação 011:
registrada no Worker sobre o cliente de `AddAnthropicClient` e chamada pelo `StatementImportProcessingService`). Segue o padrão da leitura de
fatura: streaming, `max_tokens` 64000, mesmo tratamento de raciocínio por modelo
(`ResolveReasoning`) e substituição do modelo por chamada. A requisição monta um bloco `document`
(PDF), blocos `image` em ordem com rótulo `File N:` ou o texto da planilha, delimitados como dado,
seguidos das categorias de receita (`<income_categories>`) e de despesa (`<expense_categories>`) do
usuário e da data de hoje. O prompt exclui dos itens saldos, limite, valores bloqueados, lançamentos
futuros e totais. Os saldos inicial e final, com sinal, vão para os dados do extrato. O JSON é
compacto, com valor positivo e direção (`c`/`d`; sem direção, vale o sinal), datas com ano
opcional e pendências em português. Erros são lançados como `StatementDocumentAnalysisException`:
chave ausente, recusa, resposta truncada (a mensagem pede um período menor), JSON inválido e 4xx
são definitivos; rede, 5xx, 429/529 e streaming interrompido são temporários;
`Email/` — `LogEmailSender` (provedor `Log`: não envia, só registra tipo, ID do item e ID do
usuário), `ResendEmailSender` (provedor `Resend`: `POST https://api.resend.com/emails` por
`HttpClient` nomeado `resend`, com timeout de 30 s e `Idempotency-Key` com o ID do item; 429, 5xx,
rede e tempo esgotado são temporários e os demais 4xx definitivos; do corpo de erro só o código
`name` é guardado) e `EmailServiceCollectionExtensions.AddEmailSender(configuration)`, que valida a
seção `Email` na subida e registra o provedor de `Email:Provider`;
`Spreadsheets/XlsxTextExtractor`; `Statements/OfxStatementReader` — `IOfxStatementReader`, leitor
nativo de extrato OFX de conta para a importação de extrato (especificação 011, usado no envio do OFX):
aceita OFX 1.x em SGML, com elementos sem fechamento, e OFX 2.x em XML, decidindo pelo conteúdo e
não pela extensão ou pelo MIME; decodifica pelo BOM quando houver e, sem BOM, como UTF-8 sempre que
o conteúdo for UTF-8 válido, mesmo que o cabeçalho (`CHARSET`/`ENCODING`) ou a declaração XML diga
Windows-1252/ISO-8859-1 (o Nubank declara `CHARSET:1252` e grava em UTF-8); conteúdo que não é
UTF-8 válido é lido como Windows-1252; devolve banco (`FI/ORG`), agência, conta, tipo, período (`DTSTART`/`DTEND`), saldo
(`LEDGERBAL`) e os lançamentos com data do calendário à meia-noite UTC (sem conversão de fuso),
valor com o sinal do arquivo (vírgula ou ponto decimal), `FITID`, `TRNTYPE` e descrição de
`NAME`/`MEMO` (até 500 caracteres). Recusa com `InvalidStatementFileException` (400) arquivo
vazio, acima de 5 MB, sem `<OFX>`, com DTD ou entidade, XML malformado, extrato de cartão
(`CREDITCARDMSGSRSV1`), sem `STMTRS`, com mais de uma conta ou com mais de 5.000 lançamentos);
`Statements/OfxCreditCardStatementReader` — `IOfxCreditCardStatementReader`, leitor nativo da fatura
de cartão em OFX (bloco `CCSTMTRS`, especificação 016; registrado na API Operacional e usado no
upload OFX da importação de fatura): mesmas regras de leitura do extrato, devolve emissor (`FI/ORG`, ou `FID`), período
(`DTSTART`/`DTEND`) e os lançamentos com o sinal do arquivo (negativo = compra); `ACCTID` e
`LEDGERBAL` não são lidos. Recusa com `InvalidInvoiceFileException` (400) arquivo inválido, acima
de 5 MB, com DTD ou entidade, extrato de conta (`BANKMSGSRSV1`/`STMTRS`), sem `CCSTMTRS`, com mais
de um cartão, sem lançamentos ou com mais de 5.000 lançamentos. Os dois leitores compartilham o
`Statements/OfxParser` interno (codificação, SGML/XML, DTD, limites, datas, valores e descrição),
`WorkerControl/` (`WorkerCommandQueueService`), `Observability/` e `Configuration/`
(`EnvironmentValidator` e `EnvironmentRequirements`: verificação das variáveis de ambiente na
subida das APIs e do Worker, refletida no `/health`).

Em `Repositories/`, o `UserInactivityNoticeRepository` (especificação 014) faz a seleção dos candidatos aos avisos de
ausência em uma agregação a partir de `users`, sem carregar todos em memória:
- ficam de fora os excluídos e quem tem assinatura `Premium` em `Trial`, `Active` ou `PastDue`
  (enums gravados como número);
- entram presença, controle e preferência de lembretes;
- a referência é o `lastAccessAt` da presença; sem presença, a referência do ciclo já registrado
  ou, sem ciclo, a presença mais antiga da base; sem nenhuma, o usuário fica de fora;
- o tipo devido segue a policy, e um `$facet` devolve os primeiros (avisos finais, depois a
  referência mais antiga) e o total devido.

As reservas do lembrete e do aviso final são updates condicionais com upsert ("ainda não enviado
neste ciclo"), que reiniciam o ciclo anterior no mesmo update; a execução que perde a corrida
esbarra no índice único em `userId` e não reserva. Os métodos de desfazer apagam só a reserva
feita naquele instante.

### `MoneyManager.Observability`
Logging estruturado de processos: `IProcessLogger`/`ProcessLogger`, `LogStep`,
`ProcessLogDocument`, `IProcessLogStore` e extensões de DI. Usado pelo Worker e
pelas APIs para persistir logs de execução consultáveis pelo backoffice.

---

## 6. Modelo de dados (domínio)

Entidades principais (`src/Supports/MoneyManager.Domain/Entities`):

| Entidade | Descrição |
|---|---|
| `User` | Usuário do sistema (senha com hash BCrypt), com `EmailConfirmedAt` (confirmação do e-mail atual) e `EmailConfirmationDeadline` (cadastro ou troca de e-mail + 7 dias; vazio nos usuários anteriores à confirmação de e-mail) |
| `UserSettings` | Preferências (moeda, formato de data, dia de fechamento do mês, orçamento padrão, tema, notificações), o consentimento do assistente (`AssistantConsentAcceptedAt`, `AssistantConsentVersion`) e a desativação dos lembretes de ausência por e-mail (`InactivityRemindersDisabledAt`, vazio = ativos), gravada só por `PUT /api/settings/inactivity-reminders` com atualização de campo no `UserSettingsRepository` (nunca pelo `PUT /api/settings`) — coleção `user_settings` |
| `Account` | Conta financeira (corrente, poupança, dinheiro, investimento) — cartões de crédito são a entidade `CreditCard` |
| `Category` | Categoria de receita ou despesa |
| `Transaction` | Lançamento em conta (receita, despesa, transferência e tipos de investimento) com impacto no saldo (campos opcionais `StatementImportId` e `ImportFingerprint` quando vem de importação de extrato, `Source = "statement_import"`) |
| `Budget` | Orçamento mensal por categoria |
| `CreditCard` | Cartão de crédito com limite e fechamento |
| `CreditCardInvoice` | Fatura mensal (Pending, Open, Closed, Paid, Overdue) |
| `CreditCardTransaction` | Compra no crédito com parcelamento (campos opcionais `InvoiceImportId` e `ImportFingerprint` quando vem de importação de fatura) |
| `CreditCardInvoiceImport` | Job de importação de fatura de cartão por IA ou OFX (status, origem `Pdf`/`Images`/`Spreadsheet`/`Ofx`, dados da fatura, titulares, alertas e itens extraídos para revisão) — coleção `credit_card_invoice_imports` |
| `CreditCardInvoiceImportFile` | Arquivo normalizado de uma importação (JPEG, PDF ou texto da planilha), apagado ao fim do processamento e com índice TTL de 24 h — coleção `credit_card_invoice_import_files` |
| `AccountStatementImport` | Job de importação de extrato de conta corrente, poupança ou investimento (status, origem OFX/PDF/imagens/planilha, dados do extrato com período e saldos, alertas gerais e itens com situação na comparação com a conta — nova, possível duplicada, já cadastrada ou já importada — e a transação existente correspondente) — coleção `account_statement_imports`. Envio de OFX (lido na hora) ou de PDF, imagens e `.xlsx` (lidos pela IA no Worker), consulta, confirmação e descarte, com telas Web (envio, acompanhamento da leitura, revisão e lista em `/accounts/statement-imports`, indicador no header e avisos por toast) |
| `AccountStatementImportFile` | Arquivo normalizado de uma importação de extrato lida pela IA (JPEG, PDF ou texto da planilha; OFX não é guardado), apagado ao fim do processamento e com índice TTL de 24 h — coleção `account_statement_import_files` |
| `RecurringTransaction` | Transação recorrente (diária, semanal, quinzenal, mensal, trimestral, semestral, anual) |
| `Subscription` | Assinatura do usuário (plano/pagamento) |
| `BankConnection` | Conexão Open Finance com instituição bancária |
| `FinancialHealthSettings` | Metas do usuário (perfil, percentuais de aporte, reserva, FIRE) |
| `PatrimonyBucket` | Balde de patrimônio (reserva de emergência ou FIRE) |
| `MonthlySnapshot` | Snapshot mensal do patrimônio |
| `UserReport` | Relato/feedback do usuário |
| `UserPresence` | Presença do usuário, um documento por usuário: primeiro e último login, último acesso, contador de logins, dias distintos com acesso (dia de Brasília, com o último dia contado em `LastActiveDay`) e plataforma do último acesso (`UserPlatform`); sem IP, nome, e-mail ou User-Agent — coleção `user_presences`, com índice único em `userId` e índice em `lastAccessAt`. Gravada só por upsert atômico no login e na renovação de sessão; apagada no fluxo LGPD |
| `EmailOutboxItem` | Item da fila de e-mails: usuário (opcional), destinatário, tipo (`EmailType`), valores dos placeholders e cabeçalhos extras opcionais (`headers`; ambos apagados após o envio ou a falha definitiva, junto com o destinatário quando não há usuário), situação (`EmailOutboxStatus`), tentativas, próxima tentativa, início do envio, motivo da última falha, criação e envio — coleção `email_outbox`, com TTL de 30 dias em `createdAt`, índice de reserva `status + nextAttemptAt` e índice `userId + type + createdAt`; apagada no fluxo LGPD |
| `UserToken` | Token enviado por e-mail, de uso único (o de desativação dos lembretes de ausência é reutilizável enquanto válido): usuário, finalidade (`UserTokenPurpose`), hash SHA-256 do token (o texto claro só existe no link), e-mail para o qual foi emitido, validade, uso, invalidação e criação — coleção `user_tokens`, com índice único em `tokenHash`, índice `userId + purpose` e TTL de 7 dias após `expiresAt`; apagada no fluxo LGPD |
| `InactiveAccountDeletionRequest` | Pedido de exclusão de conta inativa pelo admin (especificação 015): usuário (só o ID), admin (`RequestedBy`), motivo, situação (`InactiveAccountDeletionRequestStatus`), `IsActive` (verdadeiro em `Pending` e `Processing`), código da regra que cancelou (`CancelReason`), tipo do erro (`ErrorType`), execuções, contagens apagadas por coleção (`DeletedCounts`) e total (`TotalDeleted`), quando o e-mail de conta excluída foi enfileirado (`DeletedEmailQueuedAt`), pedido, início, fim e atualização — coleção `inactive_account_deletion_requests`, com índice único parcial em `userId` sobre `isActive: true`; **não** é apagada no fluxo LGPD (`UserDataCollections.Exceptions`), porque é o registro do resultado da exclusão |
| `UserInactivityNotice` | Controle dos avisos de ausência (especificação 014), um documento por usuário: referência de inatividade do ciclo (`CycleAccessAt`), data do lembrete (`ReminderSentAt`), data do aviso final (`FinalNoticeSentAt`) e a partir de quando a conta pode ser excluída (`DeletionEligibleAt`, data do aviso final + prazo, a mesma do e-mail), criação e atualização. Quando a referência atual é posterior a `CycleAccessAt` (a pessoa voltou a acessar), as datas são do ciclo anterior e não valem; o próximo envio as reinicia no mesmo update. Gravado só pelas reservas condicionais do `UserInactivityNoticeRepository` — coleção `user_inactivity_notices`, com índice único em `userId`; apagada no fluxo LGPD |
| `EmailTemplate` | Template editável de um tipo de e-mail (dados do sistema, sem usuário): o `EmailType` como `_id` (um por tipo), assunto, corpo em Markdown, HTML e texto puro gerados dele (sem o layout fixo), última alteração e operador (`system` no padrão) — coleção `email_templates`, com os padrões criados pela API Backoffice |
| `AssistantConversation` | Conversa do usuário com o assistente financeiro (título, última mensagem, contagem, soft delete) — coleção `assistant_conversations` |
| `AssistantMessage` | Pergunta ou resposta do assistente: status (`Processing`, `Ok`, `Error`, `Timeout`, `Refused`), chamadas de ferramenta com resultado resumido, tabelas de exibição, cópia dos cartões de confirmação (`ActionProposals`), modelo, versão do prompt, tokens (inclusive de cache), custo em Decimal128, latência, iterações e avaliação 👍/👎 embutida — coleção `assistant_messages`. Um índice único parcial (`userId_processing_unique`) permite só uma pergunta em andamento por usuário |
| `AssistantPendingAction` | Alteração proposta pelo assistente (recategorização de uma transação, `Recategorize`, ou em lote, `RecategorizeBatch`): resposta e conversa de origem, antes e depois (`AssistantRecategorizationPayload`, com cópia da descrição, data, valor e parcelas; no lote, um `AssistantRecategorizationItem` por transação em `Items`, cada um com o seu payload, situação `AssistantRecategorizationItemStatus` — `Pending`, `Applied`, `Failed`, `NotSelected` — e mensagem de falha), situação (`Pending`, `Confirmed`, `Cancelled`; `Expired` é calculado), prazo `ExpiresAt` de 10 minutos e data da decisão — coleção `assistant_pending_actions`, com índice `userId + status` e TTL parcial (`expiresAt_pending_ttl`) que apaga só a proposta vencida ainda pendente. A resposta guarda a cópia do cartão em `AssistantMessage.ActionProposals` |
| `AssistantPrompt` | Versão do system prompt do assistente (uma única ativa; global, sem usuário) — coleção `assistant_prompts` |
| `AssistantSettings` | Documento único (`_id = "global"`) com liga/desliga, modelo, cota diária, teto de custo mensal e limiar de alerta de erro, editado pelo operador (global, sem usuário) — coleção `assistant_settings` |

Enums: `AccountType`, `CategoryType`, `TransactionType`, `TransactionStatus`,
`RecurrenceFrequency`, `InvoiceStatus`, `CreditCardTransactionType`,
`BankConnectionStatus`, `SubscriptionStatus`, `PlanType`, `UserStatus`, `UserPlatform`,
`OnboardingStrategy`, `InvoiceImportStatus`, `InvoiceImportSourceType`,
`InvoiceImportHolderType`, `InvoiceImportCardType`, `InvoiceImportWarningCode`,
`StatementImportStatus`, `StatementImportSourceType`, `StatementImportWarningCode`,
`StatementImportMatchStatus`,
`AssistantMessageRole`, `AssistantMessageStatus`, `AssistantFeedbackRating`,
`AssistantPendingActionStatus`, `AssistantPendingActionType`, `AssistantRecategorizationItemStatus`,
`AssistantTransactionSource`, `EmailType` (`EmailConfirmation`, `PasswordReset`,
`PasswordChanged`, `EmailChangedNotice`, `InactivityReminder`, `InactivityFinalNotice`,
`InactiveAccountDeleted`), `EmailOutboxStatus` (`Pending`, `Sending`, `Sent`,
`Failed`), `UserTokenPurpose` (`EmailConfirmation`, `PasswordReset`, `InactivityReminderOptOut`; gravado como texto),
`InactiveAccountDeletionRequestStatus` (`Pending`, `Processing`, `Completed`, `Cancelled`,
`Failed`; gravado como texto).

---

## 7. Modelo de desenvolvimento e boas práticas

### Nomenclatura
- Classes, métodos, propriedades: **PascalCase** (inglês).
- Variáveis locais e parâmetros: **camelCase** (inglês).
- Comentários e mensagens de log: **português** (apenas onde a lógica é não-óbvia).
- DTOs de request com sufixo `RequestDto` (ex.: `CreateTransactionRequestDto`).
- DTOs de response com sufixo `ResponseDto` (ex.: `TransactionResponseDto`).
- Interfaces com prefixo `I` (ex.: `ITransactionRepository`).

### O que **nunca** fazer
- Lógica de negócio em Controllers.
- Queries diretas ao MongoDB fora dos Repositories.
- Validação dentro dos Services (vai nos Validators).
- Referenciar Infrastructure a partir de Domain ou Application.
- Adicionar pacotes NuGet sem pedido explícito.
- Alterar assinatura pública ou renomear membros públicos sem instrução explícita.
- Deletar arquivos/pastas sem instrução explícita.
- Introduzir CQRS ou MediatR.

### Checklist obrigatório de toda alteração
Definido em **`AGENTS.md`** (raiz), que vale para pessoas e para qualquer IA
(`CLAUDE.md` importa o mesmo arquivo; `.github/copilot-instructions.md` repete o resumo):
1. Rodar e atualizar os testes unitários (`dotnet test MoneyManager.sln`).
2. Atualizar a documentação em `docs/` afetada pela mudança.
3. Registrar a mudança no changelog do frontend
   (`src/Frontends/MoneyManager.Web/public/changelog.md`) com nova versão —
   patch para correções, minor para funcionalidades.
4. Build sem erros, fluxo LGPD e remoção completa de features.

O hook `.githooks/commit-msg` e o workflow `change-guard.yml` verificam o item 3
automaticamente (veja a seção 9).

### Convenções de entrega de código
- Ordem de entrega das camadas: **Domain → Application → Infrastructure → Presentation**.
- Cada arquivo em bloco separado com o caminho completo no topo.
- Garantir que o código compila e passa nos testes antes de entregar.
- Ao alterar uma feature, atualizar os testes existentes e adicionar novos quando necessário.
- **LGPD:** ao adicionar uma feature que persiste dados de usuário no banco,
  incluir a coleção na lista única `UserDataCollections`, usada pelo fluxo de deleção
  de dados (`AccountDeletionService`); o teste de cobertura falha se ela ficar de fora.

> Referência complementar: `AGENTS.md` (fonte destas convenções),
> `.github/copilot-instructions.md` e os guias em `docs/DOTNET-GUIDE.md` e
> `docs/NEXTJS-GUIDE.md`.

---

## 8. Testes

- **Framework:** xUnit · **Mocks:** NSubstitute (`Substitute.For<IInterface>()`).
- Projeto: `tests/MoneyManager.Tests` com subpastas `Domain/`, `Application/`,
  `Presentation/` espelhando as camadas. Referencia a API Operacional, a API Backoffice e o
  Worker, então os controllers das duas APIs são testados em `Presentation/Controllers/`.
- Padrão **Arrange / Act / Assert** com comentários de seção.
- Um `Assert` por teste sempre que possível.
- Cobertura mínima: **caminho feliz + ao menos um caso de erro** por service.
- `InternalsVisibleTo` habilitado em Application para testar membros internos.

Executar: `dotnet test MoneyManager.sln`. O workflow `.github/workflows/dotnet-tests.yml`
roda build e testes (.NET 10) em todo push/PR para `main` e `develop`.

**Avaliação do assistente.** `tests/MoneyManager.Assistant.Evals` é um projeto console, incluído
na solução, mas não é projeto de teste. Ele roda os 34 casos de `cases.json` contra o
`AssistantService` real e grava um relatório (ver `docs/PROJECT_SETUP.md`).

- **Banco:** um próprio (`MoneyManagerEvals`), recriado a cada execução com uma seed
  determinística.
- **Valores esperados:** calculados da seed por `EvalFacts`, sem passar pelo código do app.
- **Execução:** manual ou pelo workflow `assistant-evals.yml` (disparo manual, segredo
  `ANTHROPIC_API_KEY`).
- **Ferramentas e validators:** entram por varredura do assembly da Application, então uma
  ferramenta nova já participa da avaliação. Casos para ela precisam ser acrescentados ao
  `cases.json`.
- **Escrita:** os casos de recategorização conferem que a ferramenta certa foi chamada (individual
  ou em lote) e, com `maxProposedTransactions`, que as transações propostas na resposta não passam
  do teto por resposta. A contagem vem das propostas gravadas na mensagem.
- **Testes unitários:** a seed, o gabarito, a conferência e a retomada são testados em
  `tests/MoneyManager.Tests/Evals/`.

O frontend não tem suíte de testes; a verificação é `npx tsc --noEmit -p .` (feita no CI
pelo `change-guard.yml`) e `npx eslint` nos arquivos alterados.

---

## 9. Build, execução e deploy

### Pré-requisitos
- .NET 10 SDK, Node.js + npm, MongoDB acessível em `mongodb://localhost:27017`
  (ex.: `docker run -d --name mongodb -p 27017:27017 mongo:7`).
- `npm ci` já executado em `src/Frontends/MoneyManager.Web` e `.../MoneyManager.Backoffice`.

### Desenvolvimento local (`dev.sh`)
```bash
./dev.sh operational   # API Operacional + Frontend Web
./dev.sh admin         # API Backoffice + Frontend Backoffice
./dev.sh all           # as 4 aplicações
```

### Docker
Não há `docker-compose.yml` no repositório. Existem Dockerfiles dedicados na raiz
(`Dockerfile.api`, `Dockerfile.admin-api`, `Dockerfile.worker`) e um Dockerfile em
cada frontend (`src/Frontends/MoneyManager.Web/Dockerfile`,
`src/Frontends/MoneyManager.Backoffice/Dockerfile`).

### Verificações automáticas
- **Hook local** — ative uma vez por clone com `git config core.hooksPath .githooks`.
  O `commit-msg` bloqueia commits com código em `src/` sem atualização do changelog
  (exceto com `[skip changelog]` na mensagem) e avisa quando código .NET muda sem
  alteração em `tests/`.
- **CI (GitHub Actions)** — em push/PR para `main`/`develop`:
  `dotnet-tests.yml` (build + testes) e `change-guard.yml` (changelog obrigatório,
  aviso de testes não alterados e type-check do frontend Web). A avaliação do assistente
  (`assistant-evals.yml`) só roda por disparo manual.

### Deploy (Railway)
Configurado via arquivos `railway.*.toml` (`railway.api.toml`,
`railway.admin-api.toml`, `railway.worker.toml`, `railway.web.toml`,
`railway.admin.toml`) e scripts `deploy-railway.sh` / `deploy-railway.bat` /
`deploy.ps1` / `deploy.sh`. Ver `RAILWAY.md` e `docs/RAILWAY_QUICK_START.md`.

### Variáveis de ambiente relevantes
- **MongoDB:** `MongoDB__ConnectionString`, `MongoDB__DatabaseName`.
- **JWT operacional:** `Jwt__SecretKey`, `Jwt__Issuer`, `Jwt__Audience`, `Jwt__ExpirationHours`.
- **CORS (API Operacional):** `AllowedOrigins` ou `ALLOWED_ORIGIN` (obrigatório;
  aceita várias origens separadas por vírgula).
- **Criptografia:** `Encryption__Key` — idêntica na API e no Worker.
- **Admin:** `ADMIN_AUTH_SECRET`, `ADMIN_USERNAME`, `ADMIN_PASSWORD`, `ADMIN_ROLE`,
  `ADMIN_PORTAL_ALLOWED_ORIGINS` (têm precedência sobre `AdminAuth__*` e
  `AdminCors__AllowedOrigins__*`).
- **Frontends:** `NEXT_PUBLIC_API_URL` (web, embutida no build) /
  `ADMIN_API_URL` e `NEXT_PUBLIC_ADMIN_API_URL` (backoffice).
- **Integrações:** `Anthropic__ApiKey`/`Anthropic__Model` (IA — compartilhadas entre API e Worker), `InvoiceImport__FallbackModel` (Worker — modelo da leitura de contingência da importação de fatura, padrão `claude-sonnet-5-5`), `StatementImport__FallbackModel` (Worker — idem na importação de extrato), `AssistantRetentionSchedule__RetentionMonths` (Worker, opcional — meses sem mensagem até a conversa do assistente ser apagada, de 1 a 120, padrão 12), `InactivityNoticeSchedule__*` (Worker, opcionais — horário, fuso e regras dos avisos de ausência: `Hour` 10, `ReminderDays` 45, `FinalNoticeDays` 60, `MinDaysBetweenNotices` 7, `DeletionGraceDays` 15 e `MaxEmailsPerRun` 50; fora da faixa o Worker não sobe), `Email__Provider` (Worker — `Log`, padrão, ou `Resend`), `Email__ResendApiKey` (Worker — só por variável de ambiente; obrigatória com `Resend`, senão o Worker não sobe), `Email__FromAddress`/`Email__FromName` (remetente), `Email__WebBaseUrl` (Worker e API Operacional — URL do Web nos links; a API monta o link de confirmação com ela e não sobe se não for uma URL http(s) absoluta), `Email__ApiBaseUrl` (Worker — URL pública da API Operacional, usada no cabeçalho `List-Unsubscribe` dos lembretes de ausência; padrão `http://localhost:5000` e `https://api.moneymanager.com.br` em `appsettings.Production.json`; o Worker não sobe se não for uma URL http(s) absoluta), `EmailConfirmation__EnforceAfterDeadline` (API Operacional — bloqueia quem passou do prazo sem confirmar o e-mail; padrão `false`, só ligar depois de o envio pelo domínio funcionar), `EmailOutbox__*` (Worker, opcionais — intervalo, tentativas, item preso e itens por ciclo), `InactiveAccountDeletion__PollIntervalSeconds` (Worker, opcional — intervalo de verificação dos pedidos de exclusão de contas inativas, padrão 15, de 1 a 3600; fora da faixa o Worker não sobe), `Efi__*`
  (EfiBank). `Assistant__*` (opcionais, API Operacional) sobrescrevem os limites técnicos e a
  tabela de preços do assistente definidos na seção `Assistant` do `appsettings.json`;
  `Assistant__Pricing__*` também existe no Backoffice, que só aceita modelos dessa tabela, e precisa
  ser mudado nos dois serviços ao mesmo tempo. A API key do Banco MCP (Pluggy) é informada
  por cada usuário e salva criptografada.

As variáveis acima são verificadas na subida de cada serviço (`EnvironmentRequirements`). Uma variável
crítica com problema impede a subida, e uma de funcionalidade deixa o `/health` em `degraded`. Detalhes em
[RAILWAY_QUICK_START.md](RAILWAY_QUICK_START.md#-verificação-de-variáveis-de-ambiente-na-subida). Ao criar
um segredo ou integração novo, inclua-o em `EnvironmentRequirements`.

---

## 10. Integrações externas

| Integração | Componente | Uso |
|---|---|---|
| **Anthropic (Claude)** | `AnthropicReceiptAnalysisService` | Análise de comprovantes por imagem → JSON estruturado (descrição, valor, data, categoria). Chamada pelo SDK oficial (`IAnthropicClient` de `AddAnthropicClient`), resposta única, raciocínio desligado e `max_tokens` 1024. Erros viram `InvalidOperationException`: chave ausente, rede ou tempo esgotado → "indisponível"; status de erro da API → "Falha na extração do comprovante. Status: …" (o `ReceiptsController` responde 502 nos dois casos). Registrado na API Operacional |
| **Anthropic (Claude)** | `AnthropicLlmClient` / `ILlmClient` | Chamadas do assistente financeiro (`AssistantService`): Messages API em streaming (`CreateStreaming`), com ferramentas, `max_tokens` de `Assistant:MaxOutputTokens`, esforço `low`, cache de prompt e raciocínio devolvido sem alteração entre as voltas. Cliente do SDK próprio com `Assistant:MaxRetries` novas tentativas (429, 5xx, rede), que só acontecem antes de a resposta começar; um evento de erro no meio do streaming ou a conexão encerrada sem `message_stop` encerram a chamada, sem repetir texto. O loop cancela a chamada ao fim de `Assistant:TimeoutSeconds`. Falhas viram `LlmException` (`provider_rate_limited`, `provider_unavailable`, `provider_rejected`, `provider_invalid_response`). Registrado na API Operacional |
| **Anthropic (Claude)** | `AnthropicInvoiceDocumentAnalysisService` / `IInvoiceDocumentAnalysisService` | Leitura de fatura de cartão (PDF como bloco `document`, imagens como blocos `image` em ordem, planilha como texto) com resposta por streaming do SDK oficial (`IAnthropicClient.Messages.CreateStreaming`, sem novas tentativas automáticas; o fim da mensagem é conferido pelo evento `message_stop`) → dados da fatura, lançamentos (data, descrição, valor, compra/estorno, parcela, titular, cartão, origem, categoria, confiança) e pendências (em português, só problemas reais de leitura; viram alertas `UnreadableContent`). O modelo vem de `Anthropic:Model` ou, por chamada, de `InvoiceDocumentAnalysisRequestDto.Model`; o parâmetro de raciocínio é escolhido por modelo (`ResolveReasoning`: `disabled` no Haiku 5.5, `between_tools` no Sonnet 5.5, sem `thinking` e esforço `low` no Opus 5.5/Fable/Mythos, sem `thinking` em modelo desconhecido). Faturas com blocos por titular vêm em `sections` (titular, tipo nacional/internacional, subtotal impresso, repasse de IOF e itens): os itens herdam o titular do bloco (o índice `h` vale só para itens soltos, formato antigo ainda aceito), o repasse de IOF vira item com `DatedAtClosing` e o documento informa também o total dos lançamentos do período (`invoice.period`), separado do total a pagar. O prompt exclui da lista de itens pagamentos, saldo anterior, subtotais/totais, parcelas de próximas faturas, limites, opções/simulações de pagamento, tabelas de encargos e resumos. Falhas lançam `InvoiceDocumentAnalysisException` com `IsTransient` (rede, tempo esgotado, 408, 429, 5xx/529, erro temporário no meio do streaming, evento ilegível ou streaming encerrado antes do fim) ou definitiva (chave ausente, recusa, `max_tokens`, demais 4xx e erros no meio do streaming, JSON inválido); quem decide repetir é o Worker. Registrado no Worker |
| **Anthropic (Claude)** | `AnthropicStatementDocumentAnalysisService` / `IStatementDocumentAnalysisService` | Leitura de extrato de conta (especificação 011), chamada pelo `StatementImportWorker`. Mesmo transporte, raciocínio por modelo e classificação de falhas da leitura de fatura. Recebe PDF, imagens ou planilha em texto, com as categorias de receita e de despesa do usuário. Devolve os dados do extrato (banco, agência, conta, período, saldos inicial e final com sinal e data do saldo final), os lançamentos (data com ano opcional, descrição, valor positivo, crédito/débito, origem, categoria, confiança) e as pendências. Falhas lançam `StatementDocumentAnalysisException` com `IsTransient`; a resposta truncada pede um período menor |
| **Resend (e-mail)** | `ResendEmailSender` / `IEmailSender` | Envio dos e-mails da fila `email_outbox` (especificação 013) pela API HTTP do Resend, sem pacote NuGet, só pelo `EmailOutboxWorker`. Remetente `MoneyManager <nao-responder@moneymanager.com.br>`, domínio verificado no Resend (SPF, DKIM e DMARC; passo a passo em `RAILWAY_QUICK_START.md`). Enquanto o domínio não estiver verificado, usa-se o provedor `Log` (`LogEmailSender`), que não envia nada |
| **Open Finance (Pluggy via MCP)** | `BankMcpClient` / `IBankMcpClient` | Sincronização de contas e transações bancárias |
| **EfiBank** | `EfiBankPaymentGateway` / `IPaymentGateway` | Gateway de pagamento para assinaturas |
| **AES** | `AesEncryptionService` / `IEncryptionService` | Criptografia de dados sensíveis (ex.: credenciais de conexão bancária) |

---

## 11. Estrutura de pastas

```
src/
├── APIs/
│   ├── MoneyManager.Api.Operational/   ← API principal (usuários)  · :5000
│   └── MoneyManager.Api.Backoffice/    ← API administrativa        · :5243
├── Frontends/
│   ├── MoneyManager.Web/               ← Frontend do usuário (Next.js 16) · :3000
│   └── MoneyManager.Backoffice/        ← Portal admin (Next.js 16)        · :3010
├── Supports/
│   ├── MoneyManager.Domain/            ← Entidades, enums, interfaces
│   ├── MoneyManager.Application/       ← Services, DTOs, validators
│   ├── MoneyManager.Infrastructure/    ← MongoDB, repos, JWT, IA, gateways
│   └── MoneyManager.Observability/     ← Logging estruturado de processos
└── Workers/
    └── MoneyManager.Worker.Operational/ ← Jobs agendados (IHostedService)

tests/
├── MoneyManager.Tests/                 ← xUnit + NSubstitute (Domain/Application/Presentation/Evals)
└── MoneyManager.Assistant.Evals/       ← Avaliação do assistente (console; fora do dotnet test)

docs/                                   ← Guias (.NET, Next.js, Railway, setup) e este documento
```

---

*Documento gerado como referência de desenvolvimento. Mantenha-o atualizado ao
introduzir novas aplicações, integrações ou mudanças arquiteturais relevantes.*
