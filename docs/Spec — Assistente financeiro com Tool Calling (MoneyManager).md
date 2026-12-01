# Spec — Assistente financeiro com Tool Calling (MoneyManager)

Nov 26, 2026 · @Luan

## Visão geral

O MoneyManager ganha um assistente em linguagem natural para usuários premium. Ele responde perguntas sobre as finanças do próprio usuário chamando ferramentas (tool calling) que usam os serviços de domínio já existentes. Cada resposta pode ser avaliada pelo usuário, e o Backoffice ganha um painel para acompanhar uso, qualidade e custo.

**Por que tool calling e não RAG.** Os dados do MoneyManager são estruturados (transações, faturas, saldos, categorias). Perguntas como "quanto gastei com mercado em outubro?" pedem filtro e soma exatos, que o backend faz melhor que uma busca semântica. O LLM escolhe a ferramenta e os parâmetros, o backend calcula e o modelo escreve a resposta. RAG fica para conteúdo não estruturado, como FAQ e regras do app, se um dia fizer falta (ver Alternativas).

**Objetivos**

- Responder perguntas de consulta e análise sobre transações, cartões, contas e categorias.
- Executar ações simples de escrita (recategorizar) somente com confirmação explícita do usuário.
- Coletar avaliação 👍/👎 por resposta, com comentário opcional.
- Dar ao admin visibilidade de uso, qualidade, erros, latência e custo.
- Servir de case comprovável de agente com tool calling usado por usuários reais.

**Fora de escopo na v1**

- Conselho de investimento ou recomendação financeira personalizada.
- Ações que movimentam dinheiro ou alteram contas bancárias.
- Voz, anexos e respostas com gráficos gerados (ficam para a v2).
- Acesso para usuários não premium.

## Experiência do usuário

O assistente vive no MoneyManager.Web como um painel lateral (Sheet do shadcn/ui) aberto por um botão fixo, disponível em todas as páginas logadas. Usuário não premium não conseguem ver o botão. Devem receber um convite previamente dado pelo admin.

**Fluxo de uma pergunta**

1. O usuário digita a pergunta ou toca em uma sugestão pronta.
2. A resposta chega em streaming (SSE). Enquanto o agente trabalha, aparece um indicador do tipo "Consultando suas transações de outubro...", gerado a partir da ferramenta em execução.
3. A resposta mostra texto curto e, quando fizer sentido, uma tabela pequena (top categorias, lista de transações) renderizada a partir do resultado da ferramenta, não do texto do modelo.
4. Abaixo de cada resposta: 👍 / 👎. No 👎 abre um campo opcional com motivos rápidos (resposta errada, não entendeu, lenta, outro) e texto livre.
5. O histórico fica em conversas; o usuário pode abrir uma nova, renomear ou excluir (soft delete).

**Perguntas que a v1 precisa responder**

- "Quanto gastei com iFood em outubro?"
- "Quais foram minhas 5 maiores despesas este mês?"
- "Gastei mais com mercado em outubro ou setembro?"
- "Quanto está a fatura do Nubank e quando vence?"
- "Qual meu saldo somado em todas as contas?"
- "Tem alguma assinatura que eu pago todo mês?"
- "Muda a categoria daquele Uber de ontem para Trabalho."

**Ações de escrita**

Quando o agente propõe uma alteração, a resposta exibe um cartão de confirmação com o antes e o depois e os botões Confirmar e Cancelar. Nada é gravado antes do clique. A confirmação é um endpoint próprio, fora do loop do LLM.

**Limites visíveis ao usuário**

- Cota diária de perguntas por usuário (valor configurável no Backoffice). Ao atingir, mensagem clara com horário de renovação.
- Pergunta fora do domínio financeiro do app recebe recusa educada e sugestões do que dá para perguntar.
- Aviso fixo discreto: "O assistente pode errar. Confira valores importantes."

## Catálogo de ferramentas

A v1 tem 8 ferramentas: 7 de leitura e 1 de escrita com confirmação. Nenhuma recebe `userId`; o backend injeta o usuário do JWT em todas.

| Ferramenta | Parâmetros | Serviço de domínio | Tipo |
| --- | --- | --- | --- |
| `buscar_transacoes` | `dataInicio`, `dataFim`, `categoria?`, `texto?`, `tipo?` (conta/cartão), `ordenarPor?`, `limite?` (máx. 50) | `ITransactionService` + `ICreditCardTransactionService` | Leitura |
| `resumo_por_categoria` | `dataInicio`, `dataFim`, `tipo?`, `top?` | Agregação sobre as transações | Leitura |
| `comparar_periodos` | `periodoA`, `periodoB`, `categoria?` | Reusa `resumo_por_categoria` | Leitura |
| `saldo_contas` | nenhum | Serviço de contas bancárias | Leitura |
| `fatura_cartao` | `cartao?`, `mesReferencia?` | Serviço de faturas | Leitura |
| `listar_categorias` | nenhum | Serviço de categorias | Leitura |
| `detectar_recorrencias` | `meses?` (padrão 3) | Agrupa por descrição normalizada e valor | Leitura |
| `propor_recategorizacao` | `transacaoId`, `novaCategoriaId` | Valida e gera uma `PendingAction`; não grava | Escrita com confirmação |

**Regras para todas as ferramentas**

- Schemas em JSON Schema com descrições em português, porque a descrição é o que guia a escolha do modelo.
- Argumentos validados com FluentValidation antes da execução. Erro de validação volta ao modelo como `tool_result` com `is_error`, para ele corrigir, e não como exceção ao usuário.
- Período máximo de 24 meses por chamada.
- Retorno compacto: só os campos necessários (data, descrição, valor, categoria, conta), valores em decimal já somados. Nada de documento Mongo inteiro.
- Datas relativas ("mês passado", "ontem") são resolvidas pelo modelo com a data atual e o fuso America/Sao\_Paulo informados no system prompt.
- Cada ferramenta é uma classe que implementa `IAssistantTool` (nome, descrição, schema, `ExecuteAsync`), registrada no DI. Adicionar ferramenta nova não mexe no loop.

## Arquitetura do backend

O agente roda dentro do backend .NET 10 atual, como mais um serviço da camada Application. Sem microserviço novo na v1: as ferramentas chamam os serviços de domínio direto, e o padrão de reuso do projeto se mantém.

&#91;embedded content: arquitetura do assistente · 7 componentes\]

O AssistantService conversa com o modelo em loop; quando o modelo pede uma ferramenta, o backend a executa sobre os dados do usuário autenticado e devolve o resultado.

**Componentes**

- `AssistantController` (API): recebe a pergunta, valida, aplica `IsPremiumActive()` e cota, e abre o stream SSE.
- `AssistantService` (`Application/Services/`, interface + impl no mesmo arquivo): monta o contexto, roda o loop do agente e persiste tudo.
- `ILlmClient` (Infrastructure): abstração do provedor. Implementação inicial com a API da Anthropic (Claude), que o projeto já usa no leitor de comprovantes. A interface permite trocar de modelo ou provedor.
- `IAssistantTool` + `ToolRegistry`: catálogo das ferramentas, resolvido pelo DI.
- `AssistantUsageService`: grava tokens, custo e latência por mensagem e por chamada de ferramenta.

**Loop do agente**

1. Carrega o system prompt (versão ativa), as últimas N mensagens da conversa e a lista de ferramentas.
2. Chama o modelo com streaming.
3. Se a resposta tiver `tool_use`, executa cada ferramenta (em paralelo quando houver mais de uma), registra a `ToolCall` e devolve os `tool_result`.
4. Repete até o modelo responder só com texto ou até o limite de 6 iterações.
5. Persiste a mensagem final com uso e custo, e fecha o stream.

**Segurança e limites**

- `UserId` vem sempre do JWT, passado num `ToolContext` que as ferramentas recebem. O modelo nunca escolhe de quem são os dados.
- Ferramenta de escrita só cria `PendingAction` com expiração de 10 minutos. A gravação acontece em `POST /assistant/actions/{id}/confirm`, que confere dono, status e idempotência.
- Limites por pergunta: 6 iterações, 30 s de timeout total, teto de tokens de saída.
- Cota diária por usuário e rate limit por minuto (middleware de rate limiting do ASP.NET Core).
- Defesa contra prompt injection: descrições de transações vêm de bancos e podem conter texto arbitrário. Resultados de ferramentas são tratados como dados no system prompt, e nenhuma ação de escrita roda sem confirmação humana.
- Erros de provedor (rate limit, 5xx) têm retry com backoff (Polly). Falha final vira mensagem amigável e log com `ErrorCode`.

**System prompt versionado**

O prompt fica em uma coleção `assistant_prompts` com versão e flag de ativo. Cada mensagem registra a versão usada, o que permite comparar avaliações entre versões no painel.

## Modelo de dados (MongoDB)

São quatro coleções novas, mais um documento de configuração, todas com `UserId + IsDeleted + CreatedAt/UpdatedAt`, como as entidades atuais. A mais importante é `assistant_messages`: ela alimenta o chat e o painel.

| Coleção | Campos principais | Índices |
| --- | --- | --- |
| `assistant_conversations` | `Id`, `UserId`, `Title`, `LastMessageAt`, `MessageCount` | `UserId + LastMessageAt desc` |
| `assistant_messages` | `Id`, `ConversationId`, `UserId`, `Role` (user/assistant), `Content`, `ToolCalls[]` (nome, argumentos, resultado resumido, sucesso, `ErrorCode?`, duração em ms), `Model`, `PromptVersion`, `InputTokens`, `OutputTokens`, `CostUsd`, `LatencyMs`, `Iterations`, `Status` (ok/erro/timeout/recusa), `Feedback?` (rating, motivo, comentário, data) | `ConversationId + CreatedAt`; `CreatedAt`; `Feedback.Rating + CreatedAt`; `Status + CreatedAt` |
| `assistant_pending_actions` | `Id`, `UserId`, `MessageId`, `Type`, `Payload` (antes/depois), `Status` (pendente/confirmada/cancelada/expirada), `ExpiresAt` | `UserId + Status`; TTL em `ExpiresAt` |
| `assistant_prompts` | `Version`, `Content`, `IsActive`, `Notes` | `IsActive` |

**Decisões**

- Feedback embutido na mensagem, não em coleção separada: é 1 para 1 e simplifica as consultas do painel.
- `ToolCalls` embutido na mensagem, com o resultado resumido (contagem de itens, total) e não o payload inteiro, para não duplicar dado financeiro.
- Cota diária contada sobre `assistant_messages` com `Role = user` no dia, sem contador separado na v1.
- Configurações (cota, modelo, liga/desliga) em `assistant_settings`, documento único editável pelo Backoffice.

## API

Os endpoints do usuário ficam em `/api/assistant` e os do admin em `/api/backoffice/assistant`, com a mesma autenticação e o mesmo `ExceptionHandlingMiddleware` de hoje.

**MoneyManager.Web**

| Método e rota | O que faz |
| --- | --- |
| `POST /api/assistant/conversations/{id?}/messages` | Envia pergunta e devolve SSE com eventos `tool_start`, `tool_end`, `text_delta`, `pending_action`, `done`, `error`. Sem `id`, cria a conversa. |
| `GET /api/assistant/conversations` | Lista conversas do usuário, paginado. |
| `GET /api/assistant/conversations/{id}/messages` | Histórico da conversa. |
| `PATCH /api/assistant/conversations/{id}` | Renomeia. |
| `DELETE /api/assistant/conversations/{id}` | Soft delete. |
| `POST /api/assistant/messages/{id}/feedback` | Grava rating (`up`/`down`), motivo e comentário. Pode ser alterado depois. |
| `POST /api/assistant/actions/{id}/confirm` | Executa a ação pendente. Idempotente. |
| `POST /api/assistant/actions/{id}/cancel` | Cancela a ação pendente. |
| `GET /api/assistant/quota` | Perguntas usadas e restantes no dia. |

**MoneyManager.Backoffice**

| Método e rota | O que faz |
| --- | --- |
| `GET /api/backoffice/assistant/metrics?from&to&granularity` | KPIs e séries do dashboard. |
| `GET /api/backoffice/assistant/tools/metrics?from&to` | Uso, taxa de erro e latência por ferramenta. |
| `GET /api/backoffice/assistant/messages?rating&status&tool&userId&from&to` | Explorador de mensagens com filtros. |
| `GET /api/backoffice/assistant/messages/{id}` | Detalhe com pergunta, chamadas de ferramenta, resposta, custo e feedback. |
| `GET` e `PUT /api/backoffice/assistant/settings` | Liga/desliga, modelo, cota diária. |
| `GET` e `POST /api/backoffice/assistant/prompts` | Lista versões do prompt, cria e ativa uma versão. |

O endpoint de mensagens do usuário exige claim premium ativa no JWT. Os do Backoffice exigem a role de admin já usada hoje.

## Painel admin no Backoffice

Uma nova seção "Assistente" no MoneyManager.Backoffice, com três telas: Dashboard, Conversas e Configurações. Segue o padrão atual do Backoffice (CSS puro e fetch direto). Os gráficos usam o Lightweight Charts, que já está no projeto, ou uma lib leve de barras se ele não atender.

**Dashboard**

Filtro de período no topo (7, 30, 90 dias ou personalizado), comparando com o período anterior.

| KPI | Definição |
| --- | --- |
| Perguntas | Mensagens `Role = user` no período |
| Usuários ativos | Usuários distintos com pelo menos 1 pergunta |
| Satisfação | 👍 / (👍 + 👎), mais a taxa de mensagens avaliadas |
| Taxa de erro | Mensagens com `Status` erro ou timeout / total |
| Latência | p50 e p95 de `LatencyMs` |
| Custo | Soma de `CostUsd` no período e custo médio por pergunta |
| Iterações | Média de iterações do loop por pergunta |

Gráficos abaixo dos KPIs:

- Perguntas por dia, com linha de usuários ativos.
- Satisfação por dia e por versão de prompt.
- Custo por dia.
- Tabela por ferramenta: chamadas, taxa de erro, latência média e satisfação das respostas que a usaram.
- Últimos 👎 com comentário, com link para o detalhe.

**Conversas**

Lista de mensagens com filtros por avaliação, status, ferramenta, usuário e período. O detalhe mostra a pergunta, cada chamada de ferramenta (argumentos, resumo do resultado, duração, erro), a resposta final, tokens, custo, versão do prompt e o feedback. É a tela para entender por que uma resposta saiu errada e transformar o caso em teste de avaliação.

Por LGPD, o usuário aparece pelo id e e-mail mascarado. Abrir o conteúdo de uma conversa gera um registro de auditoria.

**Configurações**

- Liga/desliga global do assistente.
- Modelo em uso e cota diária por usuário.
- Versões do system prompt: ver, criar e ativar.

## Avaliação, observabilidade, custo e LGPD

**Avaliação automatizada (evals)**

- Um conjunto inicial de 30 perguntas, cada uma com a ferramenta esperada, os argumentos esperados e o fato que a resposta precisa conter, rodando contra um usuário de teste com dados fixos (seed).
- Um projeto de testes `MoneyManager.Assistant.Evals`, rodado manualmente e no CI antes de ativar uma nova versão de prompt ou modelo.
- Métricas do eval: acerto de ferramenta, acerto de argumentos, presença do valor correto na resposta, iterações e custo.
- Cada 👎 investigado no painel pode virar um caso novo no conjunto.

**Observabilidade**

- NLog com classe e método em inglês e mensagens em português, como no resto do projeto. Um log por chamada ao modelo e um por ferramenta, com `ConversationId` e `MessageId` para correlação.
- Alerta simples (push para o admin) se a taxa de erro do dia passar de 10% ou o custo diário passar de um teto configurado.

**Custo**

- Custo calculado por mensagem a partir dos tokens e de uma tabela de preços por modelo guardada em configuração.
- Controles: cota diária, limite de iterações, histórico curto enviado ao modelo, retorno compacto das ferramentas e prompt caching do system prompt e das definições de ferramentas.

**LGPD**

- Novo item no consentimento: as perguntas e os dados necessários para respondê-las são enviados a um provedor de IA. O assistente só libera após o aceite.
- Enviar ao modelo só os campos necessários. Nada de CPF, número de conta ou chave de API.
- Exclusão de conta e pedido de exclusão de dados apagam conversas e mensagens do assistente.
- Retenção de conversas configurável (proposta: 12 meses).

## Plano de entrega

A entrega tem quatro fases. Cada fase termina com algo utilizável, e a fase 3 é a que coloca usuários reais no recurso. Datas ainda não definidas.

| Fase | Entrega | Critério de aceite |
| --- | --- | --- |
| 1. Esqueleto do agente | `AssistantService` com loop, `ILlmClient`, 3 ferramentas (`buscar_transacoes`, `resumo_por_categoria`, `saldo_contas`), persistência de mensagens e uso, endpoint sem streaming | Responde corretamente 10 perguntas de teste; nenhuma ferramenta acessa dados de outro usuário (teste automatizado) |
| 2. Chat no Web e feedback | SSE, painel lateral, histórico de conversas, 👍/👎, cota, gate premium, consentimento LGPD, demais ferramentas de leitura | Fluxo completo no Web; cota e gate funcionando; conjunto de eval com 30 casos e acerto de ferramenta de pelo menos 90% |
| 3. Painel admin e beta | Dashboard, explorador de conversas, configurações e prompts versionados no Backoffice; liberação para os usuários premium | KPIs batem com consulta manual no Mongo; primeiros usuários reais usando |
| 4. Escrita com confirmação | `propor_recategorizacao`, `PendingAction`, cartão de confirmação, endpoints confirm/cancel | Nenhuma gravação sem confirmação (teste); confirmação idempotente; ação expira em 10 minutos |

**Critérios de sucesso do beta (primeiros 30 dias)**

- Satisfação de pelo menos 80% entre as respostas avaliadas.
- Taxa de erro abaixo de 5%.
- Latência p95 abaixo de 8 s.
- Custo médio por pergunta dentro do teto que você definir.

Esses números são propostas iniciais para ajustar depois das primeiras semanas.

## Alternativas e questões em aberto

A spec escolhe ferramentas fixas dentro do backend .NET. Estas foram as alternativas consideradas:

| Alternativa | O que seria | Por que não na v1 | Quando faz sentido |
| --- | --- | --- | --- |
| RAG sobre transações | Embeddings das transações e busca semântica | Erra somas e filtros, que são a maioria das perguntas | Para FAQ e ajuda do app, como uma ferramenta a mais (`buscar_ajuda`) |
| Text-to-query | O modelo gera a consulta Mongo | Risco de vazar dados de outro usuário e consultas pesadas | Dificilmente; ferramentas fixas cobrem o uso |
| Microserviço Python | Agente em Python com LangChain ou similar | Duplica acesso a dados e regras que já estão no .NET | Junto com o serviço de ML planejado, se o agente crescer |
| Servidor MCP do MoneyManager | Expor as mesmas ferramentas via MCP, para o usuário usar no Claude ou em outro cliente | Não substitui o chat dentro do app | Fase 5: reusa as `IAssistantTool` quase sem código novo e é um diferencial forte no currículo |
| Insights proativos | Um job semanal roda o agente e manda push com destaques ("seus gastos com delivery subiram 40%") | Precisa do agente estável primeiro | Logo após o beta, usando o push PWA que já existe |

**Questões em aberto**

- [ ] Qual modelo usar por padrão, e se vale ter um modelo mais barato para perguntas simples?  R. Seguimos usando o Haiku já configurado como modelo padrão.\

- [ ] Qual o teto de custo mensal aceitável e a cota diária inicial por usuário? R. Teto de custo deve ser 10 dolares e cota diária para o usuário, é 5 perguntas por dia.\

- [ ] O assistente entra no preço do premium ou vira um add-on? R. Apenas premium.\

- [ ] Quantos usuários premium ativos existem hoje para o beta? R. Aproximadamente 8.\

- [ ] As respostas devem mostrar a fonte ("baseado em 23 transações de outubro") com link para a lista filtrada? R. na medida do possível, sim. Porém não temos acesso a página de transações com filtro via query string.
