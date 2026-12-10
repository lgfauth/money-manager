# MoneyManager

Sistema de gerenciamento financeiro pessoal desenvolvido em **.NET 10 + MongoDB** no backend e **Next.js** no frontend, seguindo os princípios de **Clean Architecture**.

> Para uma visão técnica completa (arquitetura, aplicações, convenções e integrações), consulte `docs/instructions-for-development.md`.

## 📋 Estrutura do Projeto

```
money-manager/
├── src/
│   ├── APIs/
│   │   ├── MoneyManager.Api.Operational/   # API REST principal (usuários) — controllers, middlewares, Program.cs
│   │   └── MoneyManager.Api.Backoffice/    # API administrativa interna (operadores)
│   ├── Frontends/
│   │   ├── MoneyManager.Web/               # Frontend do usuário (Next.js 16)
│   │   └── MoneyManager.Backoffice/        # Portal de administração (Next.js 16)
│   ├── Supports/
│   │   ├── MoneyManager.Domain/            # Entidades, enums, interfaces, exceções, seeds
│   │   ├── MoneyManager.Application/       # Services, DTOs (Request/Response), Validators
│   │   ├── MoneyManager.Infrastructure/    # MongoDB, repositórios, JWT, criptografia, IA, gateways
│   │   └── MoneyManager.Observability/     # Logging estruturado de processos
│   └── Workers/
│       └── MoneyManager.Worker.Operational/ # Jobs agendados (recorrências, faturas, sync bancário etc.)
│
├── tests/
│   ├── MoneyManager.Tests/                 # xUnit + NSubstitute (Domain/Application/Presentation)
│   └── MoneyManager.Assistant.Evals/       # Avaliação do assistente (console, fora do dotnet test)
│
├── Dockerfile.api / Dockerfile.admin-api / Dockerfile.worker
├── railway.*.toml                          # Configurações de deploy no Railway
├── dev.sh                                  # Sobe os ambientes de desenvolvimento
├── AGENTS.md / CLAUDE.md                   # Regras para pessoas e agentes de IA (checklist de entrega)
├── .githooks/                              # Hooks git versionados (verificação de changelog)
└── docs/                                   # Guias de desenvolvimento e deploy
```

## 🚀 Como Executar

### Pré-requisitos

- **.NET 10 SDK**
- **Node.js + npm**
- **MongoDB** acessível em `mongodb://localhost:27017` — todos os cenários do `dev.sh`
  sobem o contêiner Docker `mongodb` (mongo:7) automaticamente; sem o script:
  ```bash
  docker run -d --name mongodb -p 27017:27017 mongo:7
  ```

### Opção 1: Script único (`dev.sh`) — recomendado

Na raiz do repositório, `./dev.sh` sobe os cenários de desenvolvimento com um único comando, cuidando de API(s) .NET e frontend(s) Next.js juntos:

```bash
./dev.sh admin         # Ambiente administrativo: API Backoffice + Frontend Backoffice
./dev.sh operational   # Ambiente operativo: API Operacional + Frontend Web
./dev.sh full          # Ambiente operativo completo: API Operacional + Frontend Web + Worker
./dev.sh worker        # Só o Worker Operacional
./dev.sh all           # Todas as aplicações (administrativo + operativo + Worker)
./dev.sh setup         # Só prepara MongoDB e a configuração local, sem iniciar nada
```

Em todos os cenários (inclusive `admin` e `setup`), o script antes:
- sobe o MongoDB no Docker se a porta 27017 estiver livre;
- roda `scripts/dev-setup.mjs`, que completa a configuração local quando um valor está
  ausente, vazio ou é placeholder. Valores já configurados não são alterados, nenhum segredo
  é impresso e esses arquivos são ignorados pelo git:
  - `appsettings.Development.json` da API Operacional e do Worker: MongoDB local (banco
    `MoneyManagerDev`), `Jwt:SecretKey` e `Encryption:Key` gerados (a mesma chave de
    criptografia na API e no Worker), chave da Anthropic copiada entre API e Worker e
    `http://localhost:3000` no CORS;
  - `appsettings.Development.json` da API Backoffice: MongoDB local, `AdminAuth:SecretKey`
    gerada e `AdminAuth:Password` gerada para o login `admin` do portal (consulte a senha no
    próprio arquivo; com `AdminAuth:Users` preenchido, a senha não é gerada);
  - `.env.local` do Web (`NEXT_PUBLIC_API_URL`) e do Backoffice (`ADMIN_API_URL=http://localhost:5243`,
    usado pelo proxy `/api/proxy` do portal);
- inicia a API Operacional com `PORT=5000` (sem `PORT`, ela escuta na 8080, padrão do Railway).

Para agentes de IA, o mesmo fluxo está na skill `.claude/skills/run-money/`.

Pré-requisitos adicionais:
- `npm ci` executado em `src/Frontends/MoneyManager.Web` e `src/Frontends/MoneyManager.Backoffice` (o script roda automaticamente se `node_modules` estiver ausente)

O script inicia cada processo em background, exibe os logs no mesmo terminal e encerra todos juntos com `Ctrl+C`. Se `Permission denied`, rode `chmod +x dev.sh` uma vez.

URLs por cenário:

| Cenário | API | Frontend |
|---|---|---|
| `admin` | http://localhost:5243 | http://localhost:3010 |
| `operational` / `full` | http://localhost:5000 | http://localhost:3000 |
| `all` | ambas acima | ambos acima |

> O Worker (`src/Workers/MoneyManager.Worker.Operational`) não tem porta: é iniciado em `full`, `worker` e `all` e processa os jobs agendados (inclusive os avisos de ausência para usuários inativos, às 10h de Brasília), a importação de fatura, a importação de extrato em PDF, imagens ou planilha e a fila de e-mails.

### Opção 2: Executar por processo

1. **Restaurar dependências:**
   ```bash
   dotnet restore MoneyManager.sln
   ```

2. **Configurar MongoDB e segredos** em `appsettings.Development.json` (ignorado pelo git) ou via variáveis de ambiente — veja [Configuração](#-configuração). `./dev.sh setup` (ou `node scripts/dev-setup.mjs`) preenche o que faltar.

3. **Executar a API Operacional:**
   ```bash
   PORT=5000 dotnet run --project src/APIs/MoneyManager.Api.Operational
   ```
   (sem `PORT`, a API escuta na 8080 — padrão do Railway — e o Web local, que aponta para a 5000, não a encontra)

4. **Executar o frontend Web:**
   ```bash
   cd src/Frontends/MoneyManager.Web
   npm run dev
   ```

5. **Acessar:**
   - Frontend: http://localhost:3000
   - API: http://localhost:5000
   - Swagger UI: http://localhost:5000/ (disponível apenas em `Development`)
   - Health check: http://localhost:5000/health

### Executar Testes

```bash
dotnet test MoneyManager.sln
```

### Avaliação do assistente (evals)

`tests/MoneyManager.Assistant.Evals` roda os 34 casos de `cases.json` contra o assistente e grava
um relatório. Não faz parte do `dotnet test`: a rodada real chama a API paga da Anthropic e não é
determinística. Use antes de ativar uma nova versão de prompt ou um novo modelo.

O executor usa o `AssistantService` de produção, com o `ILlmClient` real. Três peças são
trocadas: o relógio fica parado em 18/11/2026, não há cota nem consentimento, e o usuário de
teste é premium. Ele apaga e recria um banco próprio (`MoneyManagerEvals`; o nome precisa
conter "eval") com uma seed determinística de agosto a novembro de 2026. Os valores esperados
são calculados a partir dessa seed.

```bash
# Rodada simulada: sem chamar a API e sem custo. Confere a seed, os valores esperados e o
# executor contra o MongoDB, e estima o custo de uma rodada real.
dotnet run --project tests/MoneyManager.Assistant.Evals -- --simulate

# Rodada real: exige a chave e grava em tests/MoneyManager.Assistant.Evals/reports/<rodada>/
Anthropic__ApiKey=... dotnet run --project tests/MoneyManager.Assistant.Evals -- \
  --model claude-haiku-5-5 --prompt-version 1

# Outra versão do prompt: o texto vem de um arquivo
dotnet run --project tests/MoneyManager.Assistant.Evals -- --prompt-version 2 --prompt-file prompt-v2.md

# Continuar uma rodada interrompida (Ctrl+C), sem repetir os casos concluídos
dotnet run --project tests/MoneyManager.Assistant.Evals -- --resume <rodada>
```

- **Pasta da rodada:**
  - `run.json`: modelo, versão e hash do prompt, hash dos casos;
  - `prompt.txt`;
  - `results.jsonl`: um caso por linha, gravado ao fim de cada caso;
  - `report.md`.
- **O relatório traz:**
  - acerto de ferramenta, de argumentos e de valor (tolerância de R$ 0,01);
  - média de iterações;
  - custo total e por caso;
  - tabela de casos e detalhe das falhas;
  - quantas transações cada caso propôs recategorizar, quando propôs.
- **Código de saída:** 3 quando o acerto de ferramenta fica abaixo da meta (`--min-tool-accuracy`,
  padrão 0.9).
- **Pelo GitHub:** o workflow `assistant-evals.yml` tem disparo manual e usa o segredo
  `ANTHROPIC_API_KEY`. O relatório sai como artefato; para versioná-lo, faça o commit da pasta em
  `reports/`.
- **Mais opções:** `--help`.

## 🔑 Configuração

A API Operacional lê as configurações do `appsettings.json` e de variáveis de ambiente (o separador `__` mapeia para `:`, ex.: `Jwt__SecretKey` → `Jwt:SecretKey`). Os valores do `appsettings.json` versionado são placeholders:

```json
{
  "MongoDB": {
    "ConnectionString": "mongo_connection_string+here",
    "DatabaseName": "MoneyAgent"
  },
  "Jwt": {
    "SecretKey": "strong_text_for_secret_here",
    "Issuer": "MoneyManager",
    "Audience": "MoneyManagerUsers",
    "ExpirationHours": 1
  },
  "AllowedOrigins": ["http://localhost:5002"],
  "Encryption": { "Key": "strong_text_for_secret_here" },
  "Anthropic": { "ApiKey": "", "Model": "claude-haiku-5-5" },
  "Efi": { "ClientId": "...", "ClientSecret": "...", "CertificatePath": "..." }
}
```

Pontos de atenção:
- **CORS:** a API não sobe sem origens permitidas. Configure `AllowedOrigins` ou a variável `ALLOWED_ORIGIN` (aceita várias, separadas por vírgula), ex.: `http://localhost:3000`.
- **`Encryption:Key`** precisa ser idêntica na API e no Worker (descriptografa as API keys do Banco MCP).
- **Frontend Web:** `NEXT_PUBLIC_API_URL` (veja `src/Frontends/MoneyManager.Web/.env.example`).
- **E-mail (API Operacional):** o cadastro, a troca de e-mail e o reenvio gravam a confirmação na fila (`email_outbox`) com o link `{Email:WebBaseUrl}/confirm-email?token=…` (`http://localhost:3000` no `appsettings.json` da API). Para testar a confirmação sem o Web, leia o link no campo `placeholders.link` do item ainda pendente (o Worker apaga esse campo ao enviar) e chame `POST /api/auth/confirm-email` com o token. O pedido de recuperação de senha grava da mesma forma o link `{Email:WebBaseUrl}/reset-password?token=…` (item `PasswordReset`), usado em `POST /api/auth/reset-password`.
- **E-mail (Worker):** localmente o envio usa o provedor `Log` (seção `Email` do `appsettings*.json` do Worker): nenhum e-mail sai e o log do Worker mostra só o tipo, o ID do item da fila (`email_outbox`) e o ID do usuário. Para testar o envio real, use `Email__Provider=Resend` e `Email__ResendApiKey=<chave>` como variáveis de ambiente do Worker (a chave nunca vai para o `appsettings`); com `Resend` e sem chave o Worker não sobe. O processamento da fila tem opções na seção `EmailOutbox` (intervalo, tentativas, item preso e itens por ciclo). `Email:ApiBaseUrl` (padrão `http://localhost:5000`) é a URL da API Operacional usada no cabeçalho `List-Unsubscribe` dos lembretes de ausência; com o provedor `Log`, o log do Worker mostra só os nomes dos cabeçalhos do item, nunca os valores (que têm o token).
- **Avisos de ausência (Worker):** o `InactivityNoticeWorker` roda uma vez por dia (seção `InactivityNoticeSchedule`: 10h de Brasília, lembrete aos 45 dias, aviso final aos 60, até 50 e-mails por execução). Para testar sem esperar, ajuste `lastAccessAt` em `user_presences` no MongoDB local e use **Executar agora** na tela de jobs do Backoffice (`run-now`); o resultado aparece no histórico do job (processo `InactivityNotices`) e em `user_inactivity_notices`. O job percorre todos os usuários do banco: para não gerar avisos para as contas do `MoneyManagerDev`, rode os serviços com `MongoDB__DatabaseName=<banco descartável>`. Para ler o link de desativação antes do envio, pause o `EmailOutboxWorker` no Backoffice: o link fica em `placeholders.linkdescadastro` do item pendente.
- **Exclusão de contas inativas (Worker):** o `InactiveAccountDeletionWorker` verifica a cada 15 s (seção `InactiveAccountDeletion`) os pedidos em `inactive_account_deletion_requests` e executa um por vez. Para testar, use um banco descartável (`MongoDB__DatabaseName=<banco descartável>`), deixe um usuário elegível ajustando no MongoDB `user_presences.lastAccessAt` e `user_inactivity_notices` (`cycleAccessAt` igual ao último acesso, `finalNoticeSentAt` e `deletionEligibleAt` no passado) e peça a exclusão com `POST /api/admin/user-activity/{userId}/inactive-deletion` (exemplo no `.http` da API Backoffice, com token de Admin). O resultado fica no próprio pedido (`status`, `cancelReason`, `errorType`, `deletedCounts`), no histórico do job (processo `InactiveAccountDeletion`) e no item `InactiveAccountDeleted` da fila `email_outbox`, sem `userId`.

> **⚠️ IMPORTANTE:** nunca use os placeholders em produção — defina segredos reais via variáveis de ambiente.

## 📡 Endpoints Principais

A lista completa está no Swagger (em `Development`). Alguns exemplos:

### Autenticação

- `POST /api/auth/register` - Registrar novo usuário
- `POST /api/auth/login` - Login (token JWT em cookie httpOnly)
- `POST /api/auth/refresh` - Renovar a sessão pelo cookie `mm_refresh_token` (rotaciona os cookies e devolve o novo access token também no corpo, em `token`; registra o acesso na presença). `401` sem cookie ou com token inválido, expirado, de usuário excluído ou anterior ao logout
- `GET /api/auth/me` - Usuário autenticado, com `emailConfirmed`, `emailConfirmationDeadline` (vazio para usuários anteriores à confirmação de e-mail) e o `email` atual do cadastro
- `POST /api/auth/confirm-email` - Confirma o e-mail pelo `{ token }` do link, sem sessão (rate limit `auth`). `200` com `status` `Confirmed` ou `AlreadyConfirmed`; `400` com `code` `token_invalid`, `token_expired`, `token_used` ou `token_email_mismatch`
- `POST /api/auth/resend-confirmation` - Reenvia a confirmação de e-mail (autenticado; invalida os links anteriores). `200` com `status` `Sent` ou `AlreadyConfirmed`; `429` com `code` `email_send_limit` e `retryAfterSeconds` antes de 3 minutos do último envio ou depois de 5 em 24 horas
- `POST /api/auth/forgot-password` - Pede o link de recuperação de senha pelo `{ email }`, sem sessão (rate limit `auth`). Sempre `200` com a mesma `message` e depois de pelo menos 600 ms, exista a conta ou não; só a conta existente recebe o link de 1 hora (o limite de 1 a cada 3 minutos e 5 em 24 horas não é revelado)
- `POST /api/auth/reset-password` - Define a nova senha pelo `{ token, newPassword }` do link, sem sessão (rate limit `auth`). `204`; encerra as sessões renováveis, confirma o e-mail e enfileira o aviso de senha alterada. `400` com as mensagens das regras de senha, ou com `code` `token_invalid`, `token_expired`, `token_used` ou `token_email_mismatch`
- `POST /api/auth/logout` - Logout (revoga o access token, invalida o refresh token e remove os cookies)

**E-mail não confirmado no prazo:** com `EmailConfirmation:EnforceAfterDeadline` ligado (padrão
`false`), quem passou do prazo de 7 dias sem confirmar o e-mail recebe `403` com `code`
`email_not_confirmed` em todos os endpoints autenticados, exceto `GET /api/auth/me`,
`POST /api/auth/refresh`, `POST /api/auth/logout`, `POST /api/auth/resend-confirmation`,
`POST /api/auth/confirm-email`, `GET /api/profile`, `POST /api/profile/update-email`,
`GET /api/accountdeletion/data-count` e `POST /api/accountdeletion/delete-account`. Confirmar o
e-mail, trocá-lo (novo prazo) ou redefinir a senha libera na próxima requisição. Para testar
localmente, suba a API com `EmailConfirmation__EnforceAfterDeadline=true` e vença o prazo no banco:
`db.users.updateOne({ email: "..." }, { $set: { emailConfirmationDeadline: new Date(Date.now() - 60000) } })`
(antes da primeira requisição do usuário, ou espere 1 minuto: a situação fica em cache por 60 s).

### Configurações

- `GET /api/settings` - Configurações do usuário (cria as padrão se não existirem), com `inactivityRemindersDisabledAt` (vazio = lembretes de ausência ativos)
- `PUT /api/settings` - Salva moeda, formato de data, dia de fechamento, orçamento padrão, tema e cor; não altera a preferência de lembretes
- `PUT /api/settings/inactivity-reminders` - Ativa ou desativa os lembretes de ausência por e-mail (`{ "enabled": false }`). Responde `{ enabled, disabledAt }`; desativar de novo mantém a data original; `400` sem `enabled`

### Preferências de e-mail (sem login)

Rotas anônimas usadas pelo link do lembrete de ausência (token da finalidade `InactivityReminderOptOut`, válido por 90 dias e reutilizável), com o rate limit `email-preferences` (20 por minuto por IP):

- `POST /api/email-preferences/inactivity-reminders/opt-out` - Desativa os lembretes pelo `{ token }` do link (chamado pela página do Web). `200` com `{ enabled: false, disabledAt }`, também ao repetir (a data original é mantida); `400` com `code` `token_invalid` (desconhecido, de outra finalidade ou de conta excluída) ou `token_expired`
- `POST /api/email-preferences/inactivity-reminders/one-click?token=…` - Cancelamento em um clique (RFC 8058, cabeçalho `List-Unsubscribe-Post`): sempre `200` sem corpo, sem revelar se o token vale; só desativa com token válido
- `GET /api/email-preferences/inactivity-reminders/one-click?token=…` - Redireciona para a página do Web `{Email:WebBaseUrl}/email-preferences/opt-out?token=…`, sem alterar nada (clientes de e-mail que abrem o endereço do cabeçalho no navegador)

### Categorias, Contas e Transações

- `POST|GET /api/categories`, `GET|PUT|DELETE /api/categories/{id}`
- `POST /api/categories/defaults` (cria as categorias padrão que faltam)
- `POST|GET /api/accounts`, `GET|PUT|DELETE /api/accounts/{id}`
- `POST|GET /api/transactions`, `GET|PUT|DELETE /api/transactions/{id}`
- Data de transações (`/api/transactions`) e compras de cartão (`/api/credit-card-transactions`): no cadastro, de hoje até 30 dias atrás. Na edição (`PUT`), a janela só vale quando a data muda: mantida a data gravada, o lançamento pode ser editado (descrição, conta, categoria, observações etc.) mesmo fora dela. O controller lê a data original e a passa ao validator por `OriginalDateValidationContext`; lançamento inexistente responde `404` antes da validação

### Orçamentos

- `POST /api/budgets` - Criar orçamento
- `GET /api/budgets` - Listar orçamentos
- `GET /api/budgets/{month}` - Obter orçamento do mês (`yyyy-MM`)
- `PUT /api/budgets/{month}` - Atualizar orçamento
- `POST /api/budgets/{sourceMonth}/copy` - Copiar orçamento para outro mês

### Relatórios

- `GET /api/reports/overview?startDate=2026-01-01&endDate=2026-01-31&basis=Accrual` - Relatório consolidado do período (regime `Accrual` = competência ou `Cash` = caixa), usado pela página de Relatórios
- `GET /api/reports/summary?month=2026-01` - Resumo do mês
- `GET /api/reports/by-category?month=2026-01` - Despesas por categoria

### Importação de fatura de cartão (IA ou OFX)

- `GET /api/credit-card-invoice-imports/eligible-cards` - Cartões que aceitam importação (não sincronizados pelo Open Finance)
- `POST /api/credit-card-invoice-imports` - Upload multipart (`creditCardId` + `files`: 1 PDF até 20 MB ou 1–10 imagens JPEG/PNG/WebP até 10 MB cada, normalizadas para JPEG ≤ 5 MB, ou 1 planilha `.xlsx` até 5 MB, convertida em texto, ou 1 OFX até 5 MB, reconhecido pela extensão `.ofx` ou pelo conteúdo); PDF, imagens e planilha respondem `202` com `id` e `status` e o Worker processa em segundo plano; o OFX é lido na hora, sem IA e sem gravar o arquivo, e responde `201` já em `AwaitingReview` (`400` sem criar job para OFX inválido, de conta, sem lançamentos ou só com pagamentos)
- `GET /api/credit-card-invoice-imports` - Importações recentes do usuário
- `GET /api/credit-card-invoice-imports/{id}` - Status, dados da fatura, titulares, alertas e itens extraídos
- `POST /api/credit-card-invoice-imports/{id}/confirm` - Confirma titulares e itens (editados) e cadastra as transações na fatura do mês importado (`409` se já confirmada, cartão sincronizado ou cadastro do cartão divergente; `400` para itens inválidos)
- `DELETE /api/credit-card-invoice-imports/{id}` - Descarta a importação (`AwaitingReview` ou `Failed`)

### Importação de extrato de conta

- `GET /api/account-statement-imports/accounts` - Contas corrente, poupança e de investimento do usuário, com a indicação de sincronizada pelo Open Finance e o motivo
- `POST /api/account-statement-imports` - Upload multipart (`accountId` + `files`, um único tipo: 1 OFX até 5 MB, 1 PDF até 20 MB, 1–10 imagens JPEG/PNG/WebP até 10 MB cada e 40 MB no total, normalizadas para JPEG ≤ 5 MB, ou 1 planilha `.xlsx` até 5 MB, convertida em texto). O OFX é lido na hora e responde `201` com o job já em `AwaitingReview` (itens classificados, dados do extrato e saldo da conta na data do extrato); os demais formatos respondem `202` com o job `Queued` e o Worker os lê por IA em segundo plano. `400` para arquivo inválido, tipos misturados ou outro formato, `404` para conta inexistente ou de outro usuário, `409` para conta sincronizada ou com importação em andamento, `503` se o processamento de imagens estiver indisponível
- `GET /api/account-statement-imports` - Importações recentes do usuário
- `GET /api/account-statement-imports/{id}` - Dados do extrato, alertas e itens com a situação na comparação com a conta
- `POST /api/account-statement-imports/{id}/confirm` - Confirma os itens escolhidos e editados (data, descrição, valor, `Income`/`Expense`, categoria) e cadastra as transações na conta (`Source = statement_import`), alterando o saldo; itens já cadastrados ou já importados são pulados. `409` se já confirmada, em confirmação ou conta sincronizada; `400` para itens ou categorias inválidos
- `DELETE /api/account-statement-imports/{id}` - Descarta a importação (`AwaitingReview` ou `Failed`)

### Assistente financeiro (IA, em construção)

- `POST /api/assistant/conversations/messages` - Pergunta (`{ "question": "..." }`, até 500 caracteres) em uma conversa nova; responde em streaming SSE (`text/event-stream`) com os eventos `tool_start`, `tool_end`, `pending_action` (cartão de confirmação de uma mudança de categoria proposta), `text_delta` e, por último, `done` ou `error`. Teste com `curl -N`.
- `POST /api/assistant/conversations/{id}/messages` - Mesma pergunta em streaming, continuando uma conversa do usuário (`404` se não existir). Os status abaixo valem para as duas rotas e são devolvidos antes de o stream abrir. Só premium (`403`); desligado por padrão ou teto de custo do mês atingido (`503`); sem consentimento (`428`); cota do dia esgotada ou mais de 5 perguntas por minuto (`429`); outra pergunta em andamento (`409`)
- `GET /api/assistant/quota` - Perguntas usadas e restantes no dia (Brasília), horário de renovação, disponibilidade e situação do consentimento. Só premium
- `POST /api/assistant/consent` - Aceite do consentimento do assistente (`{ "version": "..." }`, a versão devolvida por `/quota`; `400` se não for a atual). Só premium
- `GET /api/assistant/conversations?page=1&pageSize=20` - Conversas do usuário, da mais recente para a mais antiga (até 50 por página)
- `GET /api/assistant/conversations/{id}/messages` - Histórico da conversa com textos, tabelas, cartões de confirmação (com a situação atual) e avaliações
- `PATCH /api/assistant/conversations/{id}` - Renomeia (`{ "title": "..." }`, de 1 a 60 caracteres)
- `DELETE /api/assistant/conversations/{id}` - Exclui a conversa (soft delete, `204`)
- `POST /api/assistant/actions/{id}/confirm` - Confirma a mudança de categoria proposta pelo assistente e grava pela edição manual (compra parcelada muda em todas as parcelas). Confirmar de novo devolve o mesmo resultado sem gravar. `404` para proposta de outro usuário; `409` para expirada (10 minutos), cancelada ou transação que mudou depois da proposta. Num lote, aceita o corpo opcional `{ "transactionIds": [...] }` com as transações escolhidas (sem corpo, todas; lista vazia ou id fora do lote → `400`) e devolve a situação de cada item (`Applied`, `Failed` com o motivo, `NotSelected`), sem falhar o lote inteiro por causa de um item
- `POST /api/assistant/actions/{id}/cancel` - Cancela a proposta; nada é gravado (`409` se já foi confirmada)
- `POST /api/assistant/messages/{id}/feedback` - Avalia uma resposta (`{ "rating": "up" | "down", "reason": "wrong" | "misunderstood" | "slow" | "other", "comment": "..." }`); uma nova avaliação substitui a anterior
- As rotas de conversas e avaliação exigem premium (`403`) e devolvem `404` para conversa ou mensagem inexistente, excluída ou de outro usuário

### Backoffice — Uso dos usuários (API de Backoffice, porta 5243)

- `GET /api/admin/user-activity?range&search&page&pageSize` - Uso dos usuários não excluídos, paginado no servidor (qualquer papel): nome, e-mail, cadastro, plano, contadores de login e de dias com acesso, último login, último acesso, plataforma e dias sem acesso, mais os avisos de ausência do ciclo atual (`reminderSentAt`, `finalNoticeSentAt`, `deletionEligibleAt`) e `inactivityRemindersDisabledAt`. `range` `all` (padrão), `last30`, `30to45`, `45to60`, `over60`, `noRecord` ou `finalNoticeSent` (aviso final de ausência do ciclo atual enviado, pela data a partir da qual a conta pode ser excluída); `search` por parte do nome ou do e-mail (até 100 caracteres); `pageSize` de 1 a 100. Ordem: mais tempo sem acesso primeiro, sem registro no fim (em `finalNoticeSent`, exclusão possível mais cedo primeiro). Traz `summary` (total, acessos em 7 e 30 dias, mais de 45 e mais de 60 dias sem acesso, sem registro; considera a busca, não a faixa) e `noRecordSince` (data do registro de presença mais antigo). Cada item traz `deletionEligibility`, a situação para a exclusão por inatividade (especificação 015), igual à do endpoint `deletion-info`. `400` para faixa, página ou tamanho inválidos. Cada item traz também `deletionRequestStatus`: o pedido de exclusão mais recente (`status`, `requestedAt`, `finishedAt`, `cancelReason` ou `errorType`), ou nulo
- `GET /api/admin/user-activity/{userId}/deletion-info` - Informações para decidir a exclusão de uma conta inativa (especificação 015; qualquer papel, somente leitura): situação pela regra (`Eligible`, `UserNotFound`, `PremiumActive`, `ReturnedAfterNotice`, `FinalNoticeNotSent` ou `GracePeriodNotOver`), `deletionEligibleAt`, quantidade de documentos por coleção e total, e conexões bancárias ativas. Sem nome, e-mail nem dados financeiros; `404` para usuário inexistente ou excluído
- `POST /api/admin/user-activity/{userId}/inactive-deletion` - Pede a exclusão de uma conta inativa (especificação 015; só Admin), com `{ confirmEmail, reason }`; o Worker executa em seguida. `200` com o pedido criado ou o ativo já existente (`alreadyQueued`); `400` com `code` para conta não elegível ou e-mail diferente (`EmailMismatch`) e para motivo com menos de 10 caracteres; `404` para usuário inexistente. Registrado na auditoria com o motivo, sem o e-mail digitado

### Backoffice — Templates de e-mail (API de Backoffice, porta 5243)

O `{type}` é o nome do tipo: `EmailConfirmation`, `PasswordReset`, `PasswordChanged` ou `EmailChangedNotice` (outro valor → `404`). Na subida, a API cria em `email_templates` os templates padrão que faltarem, sem alterar os existentes.

- `GET /api/admin/email-templates` - Um item por tipo: nome, assunto, se é o padrão, última alteração e placeholders permitidos e obrigatórios (qualquer papel)
- `GET /api/admin/email-templates/{type}` - Os mesmos dados mais o corpo em Markdown (qualquer papel)
- `POST /api/admin/email-templates/{type}/preview` - Monta o e-mail com o `subject` e o `markdown` enviados, sem gravar, e os dados de exemplo: assunto, HTML completo (com cabeçalho e rodapé) e texto (qualquer papel; `400` como no `PUT`)
- `PUT /api/admin/email-templates/{type}` - Grava `{ "subject": "...", "markdown": "..." }`; o próximo e-mail do tipo enviado pelo Worker já usa o texto novo (somente Admin, com auditoria). `400` para assunto ou corpo vazios ou longos demais, placeholder desconhecido ou incompleto, ou obrigatório (`{{link}}` na confirmação, na recuperação e no aviso de conta excluída por inatividade, `{{linkDescadastro}}` no lembrete de ausência e `{{dataExclusao}}` no aviso final de inatividade; o nome não diferencia maiúsculas) ausente do corpo
- `POST /api/admin/email-templates/{type}/send-test` - Grava na fila um e-mail do tipo, com o template gravado e os dados de exemplo, para `{ "toEmail": "..." }` (somente Admin, com auditoria e endereço mascarado; `400` para endereço inválido ou mais de um). Com o provedor `Log`, o Worker só registra o envio no log

### Backoffice — Assistente (API de Backoffice, porta 5243)

- `GET /api/admin/assistant/metrics?from&to&granularity` - Dashboard do assistente (qualquer papel). Datas de Brasília (`AAAA-MM-DD`, os dois dias incluídos; sem datas, os últimos 30 dias), `granularity` `day` ou `week`. Devolve KPIs com o período anterior de mesmo tamanho, séries, satisfação por versão do prompt, últimos 👎 com comentário e alertas. `400` para período invertido, só uma data, mais de 366 dias ou agrupamento inválido
- `GET /api/admin/assistant/tools/metrics?from&to` - Chamadas, taxa de erro, duração média e satisfação por ferramenta (qualquer papel)
- `GET /api/admin/assistant/messages?rating&status&tool&userId&from&to&page&pageSize` - Explorador de respostas do assistente, paginado e sem conteúdo (qualquer papel). Filtros combináveis: `rating` `up`/`down`/`none`, `status` `Ok`/`Refused`/`Error`/`Timeout`, nome da ferramenta, id do usuário e datas de Brasília. Usuário pelo id e e-mail mascarado (`lu***@gmail.com`)
- `GET /api/admin/assistant/messages/{id}` - Detalhe com pergunta, chamadas de ferramenta, resposta, tokens, custo, versão do prompt e avaliação (Operator ou Admin; `403` para Viewer, `404` se não existir). Toda abertura grava auditoria `assistant/messages/view`
- `GET /api/admin/assistant/settings` - Liga/desliga, modelo, cota diária, teto de custo mensal, limiar de alerta e modelos disponíveis (qualquer papel)
- `PUT /api/admin/assistant/settings` - Altera as configurações (somente Admin; `400` para modelo fora da tabela de preços, cota fora de 1–50 ou teto ≤ 0). Vale na pergunta seguinte
- `GET /api/admin/assistant/prompts` - Versões do system prompt, da mais recente para a mais antiga (qualquer papel)
- `POST /api/admin/assistant/prompts` - Cria a próxima versão, desativada (`{ "content": "...", "notes": "..." }`; somente Admin)
- `POST /api/admin/assistant/prompts/{version}/activate` - Ativa a versão e desativa a anterior (somente Admin; `404` se não existir)

### Dashboard

- `GET /api/dashboard/summary` - Patrimônio líquido (contas − faturas em aberto) e próximos vencimentos (faturas e recorrências)

Outros grupos: cartões de crédito e faturas, transações recorrentes, saúde financeira, conexões bancárias (Open Finance), assinaturas, análise de comprovantes, onboarding, configurações e exclusão de conta (LGPD).

## 🏗️ Arquitetura

Segue Clean Architecture com as seguintes camadas:

- **Domain**: Entidades, enums e interfaces (depende apenas de `MongoDB.Bson` e `FluentValidation`)
- **Application**: Serviços, DTOs, validações e lógica de negócio
- **Infrastructure**: Implementação técnica (MongoDB, autenticação, criptografia, integrações externas)
- **Presentation**: APIs (Operacional e Backoffice) — controllers, middlewares e composição de DI
- **Worker**: jobs agendados que consomem Application + Infrastructure diretamente

## ✨ Recursos Implementados

- ✅ Autenticação JWT (cookie httpOnly) com BCrypt e revogação no logout e na exclusão de conta
- ✅ Contas, categorias, transações, orçamentos e transações recorrentes
- ✅ Cartões de crédito com faturas e parcelamento
- ✅ Relatórios com regime de competência ou caixa
- ✅ Saúde financeira (metas, reserva, FIRE)
- ✅ Open Finance (Pluggy via Banco MCP) para sincronizar contas e cartões
- ✅ Análise de comprovantes por IA (Anthropic Claude)
- ✅ Importação de fatura de cartão por IA (PDF, imagens ou planilha `.xlsx`), processada em segundo plano pelo Worker, ou em OFX, lida na hora sem IA
- ✅ Assinatura premium (gateway EfiBank)
- ✅ Validação com FluentValidation
- ✅ Isolamento de dados por usuário
- ✅ Logging estruturado com NLog e logs de processo (`IProcessLogger`)
- ✅ Swagger/OpenAPI (em Development)
- ✅ Testes unitários com xUnit e NSubstitute
- ✅ Rate limiting nos endpoints de autenticação e nas perguntas ao assistente (por usuário)
- ✅ Middleware global de tratamento de exceções
- ✅ Health check (`/health`), com o resultado da verificação de variáveis de ambiente (`healthy` / `degraded`)

## 📝 Exemplo de Uso

### 1. Registrar novo usuário
```bash
curl -X POST http://localhost:5000/api/auth/register \
  -H "Content-Type: application/json" \
  -d '{
    "name": "João Silva",
    "email": "joao@example.com",
    "password": "Senha@123456"
  }'
```

### 2. Fazer login (salva o cookie de autenticação)
```bash
curl -X POST http://localhost:5000/api/auth/login \
  -c cookies.txt \
  -H "Content-Type: application/json" \
  -d '{
    "email": "joao@example.com",
    "password": "Senha@123456"
  }'
```

### 3. Criar conta (autenticado)
```bash
curl -X POST http://localhost:5000/api/accounts \
  -b cookies.txt \
  -H "Content-Type: application/json" \
  -d '{
    "name": "Conta Corrente",
    "type": "Checking",
    "initialBalance": 5000.00
  }'
```

## 🛠️ Tecnologias Utilizadas

- .NET 10 / ASP.NET Core Web API
- MongoDB (`MongoDB.Driver`)
- JWT Bearer + BCrypt
- FluentValidation
- NLog
- Swagger/OpenAPI (Swashbuckle)
- xUnit + NSubstitute
- Next.js, React, TypeScript, Tailwind CSS, TanStack Query
- Docker + Railway

## 🤝 Contribuindo

Toda alteração de código segue o checklist do `AGENTS.md`: testes atualizados e passando,
documentação em `docs/` revisada e changelog do frontend
(`src/Frontends/MoneyManager.Web/public/changelog.md`) com nova versão.

Ative uma vez os hooks versionados, que verificam o changelog antes de cada commit:

```bash
git config core.hooksPath .githooks
```

## 📞 Suporte

Para dúvidas sobre os endpoints, consulte o Swagger UI com a API rodando em `Development`.
