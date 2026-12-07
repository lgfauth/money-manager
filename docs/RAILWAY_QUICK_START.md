# 🚀 Quick Start - Railway Deploy

Guia rápido para publicar os serviços do MoneyManager no Railway. Cada serviço tem um arquivo `railway.*.toml` na raiz do repositório com o build já configurado.

| Serviço | Arquivo de config | Build |
|---|---|---|
| API Operacional | `railway.api.toml` (ou `railway.toml`) | `Dockerfile.api` |
| Frontend Web | `railway.web.toml` | `src/Frontends/MoneyManager.Web/Dockerfile` |
| Worker | `railway.worker.toml` | Nixpacks (`dotnet publish` do Worker) |
| API Backoffice | `railway.admin-api.toml` | `Dockerfile.admin-api` |
| Portal Admin | `railway.admin.toml` | `src/Frontends/MoneyManager.Backoffice/Dockerfile` |

## Passo a Passo Rápido

### 1️⃣ Preparar MongoDB (5 minutos)

**MongoDB Atlas (Grátis):**
```
1. Acesse https://www.mongodb.com/cloud/atlas
2. Crie conta gratuita
3. Crie cluster (M0 Free)
4. Database Access → Add User
5. Network Access → Add IP (0.0.0.0/0)
6. Copie a connection string
```

### 2️⃣ Deploy da API Operacional (10 minutos)

```bash
# 1. No Railway:
# - New Project → Deploy from GitHub
# - Selecione o repositório

# 2. Settings → Config-as-code: aponte para railway.api.toml
#    (usa Dockerfile.api e health check em /health)

# 3. Configure as variáveis:
MongoDB__ConnectionString=mongodb+srv://usuario:senha@cluster.mongodb.net
MongoDB__DatabaseName=MoneyManager
Jwt__SecretKey=sua-chave-super-secreta-minimo-32-caracteres
Jwt__ExpirationHours=1   # access token de 1 hora; a sessão é renovada pelo refresh token (7 dias)
Encryption__Key=<gere com: openssl rand -base64 48>
ALLOWED_ORIGIN=https://seu-web.up.railway.app
ASPNETCORE_ENVIRONMENT=Production

# Integrações (quando usadas):
Anthropic__ApiKey=...
Efi__ClientId=...  Efi__ClientSecret=...  Efi__CertificatePath=...

# Opcionais — normalização das imagens da importação de fatura (padrões abaixo):
ImageNormalization__MaxLongSide=1568
ImageNormalization__InitialQuality=85
ImageNormalization__MinQuality=40
ImageNormalization__QualityStep=10

# 4. A API escuta na porta definida pela variável PORT (o Railway injeta automaticamente; padrão 8080)
# 5. Copie a URL gerada (ex: https://xxx.up.railway.app)
```

> A normalização de imagens usa SkiaSharp; a biblioteca nativa de Linux vem do pacote
> `SkiaSharp.NativeAssets.Linux.NoDependencies`, então o `Dockerfile.api` não precisa de
> pacotes de sistema extras. Se ela não carregar, o upload de imagens responde `503` e o
> log registra o erro da biblioteca nativa.

> `ALLOWED_ORIGIN` é obrigatória: sem ao menos uma origem de CORS a API não inicia. Aceita várias origens separadas por vírgula.

### 3️⃣ Deploy do Frontend Web (10 minutos)

```bash
# 1. Mesmo projeto Railway → + New → GitHub Repo
# 2. Mesmo repositório, renomeie para "Web"

# 3. Settings → Config-as-code: aponte para railway.web.toml

# 4. Configure a variável usada no build:
API_URL=https://sua-api.up.railway.app
#    O railway.web.toml repassa API_URL como build arg NEXT_PUBLIC_API_URL,
#    que é embutido no bundle do Next.js durante o build.

# 5. O container expõe a porta 3000
```

> O valor embutido no build exige rebuild para ser alterado. Se a imagem Web foi
> construída com o placeholder padrão, o `entrypoint.sh` pode substituí-lo nos
> arquivos JavaScript usando `API_URL` em runtime, ao iniciar o container.

### 4️⃣ Testar (2 minutos)

```bash
# API Health:
curl https://sua-api.up.railway.app/health

# Web App:
https://seu-web.up.railway.app
```

> O Swagger só é habilitado com `ASPNETCORE_ENVIRONMENT=Development`; em produção ele não fica disponível.

## ⚡ Comandos Úteis

```bash
# Ver logs de um serviço
railway logs --service api

# Restart
railway restart --service api

# Variáveis de ambiente
railway variables
```

## 🩺 Verificação de variáveis de ambiente na subida

As duas APIs e o Worker verificam as variáveis de ambiente ao iniciar (`EnvironmentValidator`, lista por
serviço em `EnvironmentRequirements`). A verificação detecta variável ausente, vazia, com o placeholder
do appsettings (`${...}`, `strong_text_for_secret_here`, `CHANGE_ME`…) ou em formato inválido.

| Gravidade | Variáveis | Efeito |
|---|---|---|
| **Crítica** | `MongoDB__ConnectionString`, `MongoDB__DatabaseName`, `Jwt__SecretKey` (API, ≥ 32 caracteres), `ADMIN_AUTH_SECRET` (Backoffice, ≥ 32 caracteres) | O serviço **não sobe**. O deploy falha no Railway e o log mostra `[EnvCheck] … não pode iniciar` com o nome da variável |
| **Funcionalidade** | `Encryption__Key` (Base64 ≥ 48 bytes), `Anthropic__ApiKey`, `Efi__ClientId`, `Efi__ClientSecret`, `Efi__CertificatePath` (arquivo existente) | O serviço sobe **degradado**: log de erro `[EnvCheck]` por variável e aviso `iniciou DEGRADADO` |

Onde aparece:
- **Log do Railway**, na subida: procure por `[EnvCheck]`.
- **`GET /health`** das APIs: `status` passa a `degraded` e `environmentVariables.issues` lista variável,
  funcionalidade afetada e causa. Os valores nunca aparecem. O endpoint continua respondendo 200 para não
  bloquear o deploy.
- **Observabilidade do Backoffice**: o Worker e a API Backoffice gravam um ProcessLog `EnvironmentValidation`
  com falha quando há problema.

Em `Development` a verificação só registra no log e não interrompe a subida, porque os appsettings locais
usam valores de exemplo.

## 🔧 Troubleshooting Rápido

**API não inicia:**
```bash
# Procure "[EnvCheck]" no log do deploy: ele nomeia a variável crítica com problema
# Verifique as variáveis do MongoDB e do CORS
railway variables | grep -E "MongoDB__|ALLOWED_ORIGIN"

# Teste localmente
dotnet run --project src/APIs/MoneyManager.Api.Operational
```

**Web não conecta:**
```bash
# Verifique API_URL (usada no build do Web)
railway variables | grep API_URL

# Confirme que a URL do Web está em ALLOWED_ORIGIN da API
# Teste a API no navegador
https://sua-api.up.railway.app/health
```

**MongoDB erro:**
```bash
# Whitelist all IPs temporariamente
MongoDB Atlas → Network Access → 0.0.0.0/0
```

## ✅ Checklist

- [ ] Código no GitHub
- [ ] MongoDB Atlas configurado
- [ ] Railway projeto criado
- [ ] API deployada (MongoDB, JWT, Encryption e ALLOWED_ORIGIN OK)
- [ ] Web deployada (API_URL OK)
- [ ] Worker deployado (mesmas variáveis de infraestrutura da API)
- [ ] Health check da API OK
- [ ] Web App abrindo
- [ ] Login funcionando

## 🔗 URLs Importantes

Substitua `xxx` com seu domínio Railway:

- 🔌 **API**: `https://xxx-api.up.railway.app`
- ❤️ **Health**: `https://xxx-api.up.railway.app/health`
- 🌐 **Web**: `https://xxx-web.up.railway.app`

## 💡 Dicas

1. **MongoDB**: Use Atlas Free Tier (512MB grátis)
2. **Railway**: confira os créditos e limites do seu plano no painel
3. **Domínio**: Configure custom domain depois
4. **HTTPS**: Railway provê SSL automático (a API já trata os headers `X-Forwarded-*`)
5. **Logs**: Monitore o primeiro deploy

## ⏱️ Tempo Total

- MongoDB setup: 5 min
- API deploy: 10 min
- Web deploy: 10 min
- Testes: 5 min
- **Total: ~30 minutos** ⏱️

## 🆘 Ajuda

Algo não funcionou?

1. Verifique `RAILWAY.md` (na raiz do repositório) para detalhes
2. Veja logs no Railway Dashboard
3. Teste localmente primeiro
4. Connection string do MongoDB correta?
5. `Jwt__SecretKey` tem 32+ caracteres?

---

## 🔐 Worker — variáveis de ambiente obrigatórias

O serviço **Money-manager-worker** precisa das mesmas variáveis de infraestrutura da API. Em especial:

```
MongoDB__ConnectionString=<mesma connection string da API>
MongoDB__DatabaseName=<mesmo banco da API>
Encryption__Key=<MESMO valor configurado na API>
ASPNETCORE_ENVIRONMENT=Production
Anthropic__ApiKey=<MESMA chave da API>
Anthropic__Model=claude-haiku-5-5   # opcional; padrão claude-haiku-5-5
```

**Importante — `Encryption__Key`:**
- É usada para descriptografar a API key do Banco MCP dos usuários durante o sync bancário (`BankSyncWorker`).
- Precisa ser **idêntica** à da API — chaves diferentes tornam impossível descriptografar os dados já salvos.
- Gere com `openssl rand -base64 48` (somente na primeira vez; depois reutilize o mesmo valor nos dois serviços).
- Sintoma quando ausente: `System.FormatException: The input is not a valid Base-64 string` no log do worker ao iniciar o sync (o placeholder do `appsettings.Production.json` chega ao `AesEncryptionService`).

**`Anthropic__ApiKey` / `Anthropic__Model` — variáveis compartilhadas:**
- Usadas pela API (análise de comprovantes) e pelo Worker (leitura de faturas de cartão importadas, `AnthropicInvoiceDocumentAnalysisService`, e de extratos de conta em PDF, imagens ou planilha, `AnthropicStatementDocumentAnalysisService`).
- Configure-as como **Shared Variables** do projeto no Railway e referencie nos dois serviços, para que tenham sempre o mesmo valor.
- A leitura de fatura aceita qualquer modelo atual em `Anthropic__Model`: o parâmetro de raciocínio é escolhido por modelo (`thinking: disabled` no Haiku 5.5, `between_tools` no Sonnet 5.5, sem `thinking` e esforço `low` no Opus 5.5/Fable/Mythos), porque os modelos novos recusam `disabled` com erro 400.
- Sem a chave no Worker (ou com o placeholder `${Anthropic__ApiKey}` do `appsettings.Production.json`, que o .NET não expande), a leitura da fatura falha com a mensagem "O serviço de leitura de faturas não está configurado" e a verificação de ambiente aponta a variável na subida (veja abaixo).

**Importação de fatura (`InvoiceImportWorker`) — opções opcionais** (padrões em `appsettings.json`):

```
InvoiceImport__PollIntervalSeconds=10     # intervalo de verificação da fila
InvoiceImport__MaxAttempts=3              # tentativas em falha temporária da IA
InvoiceImport__StuckAfterMinutes=25       # job em processamento além disso volta para a fila
InvoiceImport__QueuedExpirationHours=24   # job na fila além disso falha (arquivos expiram em 24 h)
InvoiceImport__JobTimeoutMinutes=20       # limite de um job (todas as leituras); mantenha menor que StuckAfterMinutes
InvoiceImport__MaxJobsPerCycle=5          # jobs processados por ciclo
InvoiceImport__DefaultModelReads=3        # leituras com o modelo padrão enquanto os totais não conferem
InvoiceImport__FallbackModel=claude-sonnet-5-5  # modelo da leitura de contingência (depois das leituras acima)
```

**Importação de extrato de conta (`StatementImportWorker`) — opções opcionais** (padrões em `appsettings.json`; só PDF, imagens e planilha passam pelo Worker, o OFX é lido na API):

```
StatementImport__PollIntervalSeconds=10     # intervalo de verificação da fila
StatementImport__MaxAttempts=3              # tentativas em falha temporária da IA
StatementImport__StuckAfterMinutes=25       # job em processamento além disso volta para a fila
StatementImport__QueuedExpirationHours=24   # job na fila além disso falha (arquivos expiram em 24 h)
StatementImport__JobTimeoutMinutes=20       # limite de um job (todas as leituras); mantenha menor que StuckAfterMinutes
StatementImport__MaxJobsPerCycle=5          # jobs processados por ciclo
StatementImport__DefaultModelReads=3        # leituras com o modelo padrão enquanto os saldos não conferem
StatementImport__FallbackModel=claude-sonnet-5-5  # modelo da leitura de contingência (depois das leituras acima)
```

**Retenção das conversas do assistente (`AssistantRetentionWorker`) — opções opcionais** (padrões em `appsettings.json`):

```bash
AssistantRetentionSchedule__RetentionMonths=12  # conversas sem mensagem há mais meses que isso são apagadas (1 a 120; fora da faixa o Worker não sobe)
AssistantRetentionSchedule__Hour=4              # horário diário da execução (fuso de TimeZoneId)
```

---

## 🛡️ Backoffice (API + Portal Admin)

**API Backoffice** (`railway.admin-api.toml`):

```
MongoDB__ConnectionString=<mesma connection string da API>
MongoDB__DatabaseName=<mesmo banco da API>
ADMIN_AUTH_SECRET=<segredo próprio, diferente do Jwt__SecretKey>
ADMIN_USERNAME=<usuário do operador>
ADMIN_PASSWORD=<senha forte>
ADMIN_ROLE=admin
ADMIN_PORTAL_ALLOWED_ORIGINS=https://seu-admin.up.railway.app
```

**Portal Admin** (`railway.admin.toml`):

```
ADMIN_API_URL=https://sua-admin-api.up.railway.app
```

`ADMIN_API_URL` é usada pelas rotas server-side de login e de proxy. A configuração
atual também a repassa no build como `NEXT_PUBLIC_ADMIN_API_URL`, selecionando chamadas
diretas do navegador à API. Nessas chamadas `getAdminToken()` retorna `null` e o
token do cookie httpOnly não é injetado; requisições protegidas podem retornar 401.
Somente no modo `/api/proxy` (URL pública
ausente ou placeholder) o proxy lê o cookie e encaminha a autenticação. Para usar
esse modo, mantenha `ADMIN_API_URL` no servidor e ajuste a configuração de build
para não embutir a URL pública. Consulte o [guia Next.js](NEXTJS-GUIDE.md#23-data-flow).

## 🧹 Limpeza após a remoção das notificações push (especificação 004)

As notificações Web Push e o lembrete diário foram removidos do código. Passos manuais,
uma única vez, no ambiente publicado:

1. **Variáveis órfãs:** apague `Vapid__PublicKey`, `Vapid__PrivateKey` e `Vapid__Subject`
   (ou `VAPID_PUBLIC_KEY`/`VAPID_PRIVATE_KEY`) dos serviços **API** e **Worker** no
   Railway. A chave VAPID que esteve versionada no repositório deve ser considerada
   comprometida e não pode ser reaproveitada.
2. **Dados (MongoDB):** a coleção de assinaturas deixou de ser usada e criada. Apague-a
   (irreversível — faça backup antes, se quiser):
   ```js
   db.push_subscriptions.drop()
   ```
   Opcional: os campos antigos de preferências são ignorados pela aplicação, mas podem
   ser removidos:
   ```js
   db.user_settings.updateMany({}, { $unset: { pushRecurringProcessed: "", pushDailyReminder: "" } })
   ```
