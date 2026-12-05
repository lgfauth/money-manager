---
name: run-money
description: "Sobe localmente o MoneyManager completo (API Operacional, Web, Worker, API Backoffice e portal Backoffice) com MongoDB no Docker, para teste manual antes do deploy. Use quando pedirem para rodar, subir, iniciar ou testar as aplicações localmente."
---

# Rodar o MoneyManager localmente

Tudo passa pelo `./dev.sh` da raiz — não suba os processos à mão com outras portas
ou variáveis. Detalhes do script em `docs/PROJECT_SETUP.md` (seção "Como Executar").

## 1. Preparar (idempotente)

```bash
./dev.sh setup
```

- Sobe o contêiner Docker `mongodb` (mongo:7) se a porta 27017 estiver livre.
- Roda `scripts/dev-setup.mjs`, que completa `appsettings.Development.json` (API
  Operacional, Worker e API Backoffice) e os `.env.local` do Web e do Backoffice:
  MongoDB local (banco `MoneyManagerDev`), `Jwt:SecretKey` e `Encryption:Key` gerados se
  forem placeholder (a mesma chave de criptografia na API e no Worker), chave da Anthropic
  copiada entre API e Worker, CORS com `http://localhost:3000`, `AdminAuth:SecretKey` e
  senha do admin do Backoffice gerados, `ADMIN_API_URL=http://localhost:5243` no
  Backoffice. Não sobrescreve valores já configurados e não imprime segredos. Esses
  arquivos são ignorados pelo git. Todos os cenários do `dev.sh` também rodam esse preparo.
- Leia o resumo: um aviso `!` sobre `Anthropic.ApiKey` significa que importação de
  fatura e análise de comprovante não vão funcionar — informe o usuário.

## 2. Subir

Por padrão suba **tudo** com o cenário `all` (API Operacional + Web + Worker + API
Backoffice + portal Backoffice), em segundo plano e com log em arquivo do scratchpad
(o `dev.sh` fica em `wait`):

```bash
./dev.sh all > <scratchpad>/dev.log 2>&1   # run_in_background
```

Só use outro cenário se o usuário pedir: `full` (sem Backoffice), `operational`
(API + Web), `worker`, `admin` (só Backoffice). Não rode duas instâncias: antes,
confira se as portas 5000, 3000, 5243 e 3010 estão livres.

## 3. Conferir antes de entregar

Espere com um laço `until` em background (sem `sleep` solto) até tudo responder:

```bash
curl -s -o /dev/null -w '%{http_code}' http://localhost:5000/health        # 200 API Operacional
curl -s -o /dev/null -w '%{http_code}' http://localhost:3000/login         # 200 Web
curl -s -o /dev/null -w '%{http_code}' http://localhost:5243/health        # 200 API Backoffice
curl -s -o /dev/null -w '%{http_code}' http://localhost:3010/login         # 200 Backoffice
grep -E "InvoiceImportWorker INICIADO" <scratchpad>/dev.log               # Worker
```

No laço, pare também se o log tiver `Unhandled exception`, para não esperar à toa.
Se algo falhar, procure `Unhandled exception`, `crit:` ou `fail:` no log antes de
mexer em configuração (os `fail:` de `EnvironmentValidation` sobre `Efi__*` são
esperados localmente).

## 4. Informar ao usuário

| App | Endereço |
|---|---|
| Web | http://localhost:3000 |
| API Operacional | http://localhost:5000 (Swagger em `/`, health em `/health`) |
| Worker | sem porta; importação de fatura verificada a cada 10 s |
| Backoffice | http://localhost:3010 (login `admin`) |
| API Backoffice | http://localhost:5243 (Swagger em `/swagger`, health em `/health`) |
| MongoDB | `mongodb://localhost:27017`, banco `MoneyManagerDev` |

O banco local começa vazio: o usuário cria uma conta em `/register`. Pagamento (Efi)
não funciona localmente.

A senha do `admin` do Backoffice fica em `AdminAuth.Password` de
`src/APIs/MoneyManager.Api.Backoffice/appsettings.Development.json`: indique o arquivo e
não copie a senha na resposta.

## 5. Parar

`Ctrl+C` no terminal do `dev.sh` (ou encerrar o processo dele) para tudo; o MongoDB
continua no Docker — `docker stop mongodb` se o usuário quiser. Ao encerrar processos,
use o PID ou a porta (`fuser -k 5000/tcp 3000/tcp 5243/tcp 3010/tcp`; o Worker não tem
porta, encerre-o pelo PID). Não use `pkill -f` nem `pgrep -f` com um padrão que também
aparece na linha de comando do próprio shell: o comando encerra o próprio shell junto.

## Armadilhas conhecidas

- A API Operacional escuta em `$PORT` (padrão 8080, por causa do Railway) e ignora
  a porta do `launchSettings`; o `dev.sh` passa `PORT=5000`, que é a porta do
  `.env.local` do Web.
- O `AllowedOrigins` do `appsettings.Development.json` substitui o do
  `appsettings.json`; sem `http://localhost:3000` o login falha por CORS.
- `Encryption:Key` precisa ser Base64 de 48 bytes ou mais e igual na API e no Worker.
- O portal Backoffice chama a API pelo proxy do próprio Next (`/api/proxy`), que lê
  `ADMIN_API_URL` do `.env.local`; sem ele o login do portal responde 500. A rota
  `/api/login` do portal recebe `multipart/form-data`, não JSON.
