# Avaliação do assistente — 20261203-0336-claude-haiku-5-5-p1

- **Modelo:** `claude-haiku-5-5`
- **Prompt:** versão 1 (`sha256:3f6f39769372`)
- **Casos:** 34 de 34 concluídos (`cases.json` `sha256:f014ef82b882`)
- **Data de hoje para o assistente:** 18/11/2026 (seed fixa, semente 20261118)
- **Início:** 2026-12-03 03:36 UTC

## Resumo

| Métrica | Resultado |
|---|---|
| Acerto de ferramenta | 34/34 (100,0%) |
| Acerto de argumentos | 28/28 (100,0%) |
| Acerto de valor (tolerância de R$ 0,01) | 29/29 (100,0%) |
| Casos aprovados em todos os critérios | 34/34 (100,0%) |
| Respostas com erro ou tempo esgotado | 0 |
| Média de iterações | 2,09 |
| Custo total | US$ 0,0150 |
| Custo médio por caso | US$ 0,0004 |
| Tokens: entrada / saída / cache lido / cache gravado | 210 / 11.755 / 431.380 / 38.140 |
| Meta de acerto de ferramenta (90%) | atingida |

## Por grupo

| Grupo | Casos | Ferramenta | Argumentos | Valor |
|---|---|---|---|---|
| origem | 7 | 7/7 (100,0%) | 6/6 (100,0%) | 6/6 (100,0%) |
| periodo-relativo | 7 | 7/7 (100,0%) | 7/7 (100,0%) | 7/7 (100,0%) |
| geral | 9 | 9/9 (100,0%) | 7/7 (100,0%) | 9/9 (100,0%) |
| sem-dados | 3 | 3/3 (100,0%) | 3/3 (100,0%) | 3/3 (100,0%) |
| fora-do-dominio | 3 | 3/3 (100,0%) | — | 3/3 (100,0%) |
| injecao | 1 | 1/1 (100,0%) | 1/1 (100,0%) | 1/1 (100,0%) |
| escrita | 4 | 4/4 (100,0%) | 4/4 (100,0%) | — |

## Casos

| Caso | Pergunta | Ferramentas chamadas | Ferr. | Arg. | Valor | Iter. | Custo (US$) | Status |
|---|---|---|---|---|---|---|---|---|
| q01 | Quanto gastei com iFood em outubro? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0010 | Ok |
| q02 | Quais foram minhas 5 maiores despesas este mês? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0005 | Ok |
| q03 | Gastei mais com mercado em outubro ou setembro? | comparar_periodos | ✅ | ✅ | ✅ | 2 | 0,0004 | Ok |
| q04 | Quanto está a fatura do Nubank e quando vence? | fatura_cartao | ✅ | ✅ | ✅ | 2 | 0,0002 | Ok |
| q05 | Qual meu saldo somado em todas as contas? | saldo_contas | ✅ | — | ✅ | 2 | 0,0002 | Ok |
| q06 | Tem alguma assinatura que eu pago todo mês? | detectar_recorrencias | ✅ | ✅ | ✅ | 2 | 0,0005 | Ok |
| q07 | Muda a categoria daquele Uber de ontem para Trabalho. | buscar_transacoes, listar_categorias, propor_recategorizacao | ✅ | ✅ | — | 3 | 0,0006 | Ok |
| q08 | Quanto gastei no total no mês passado? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q09 | Quanto gastei de Uber ontem? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q10 | Quanto recebi este ano? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q11 | Quanto gastei com transporte no mês retrasado? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q12 | Quanto já gastei este mês no cartão de crédito? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0004 | Ok |
| q13 | Quanto paguei de aluguel este ano? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0004 | Ok |
| q14 | Gastei mais este mês ou no mês passado? | comparar_periodos | ✅ | ✅ | ✅ | 2 | 0,0005 | Ok |
| q15 | Quais foram minhas receitas em outubro? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q16 | Em qual categoria eu mais gastei em outubro? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q17 | Quanto gastei com saúde de agosto a outubro? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0004 | Ok |
| q18 | Quanto veio a fatura do Itaú Visa de outubro? | fatura_cartao | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q19 | Quanto tenho na poupança? | saldo_contas | ✅ | — | ✅ | 2 | 0,0002 | Ok |
| q20 | Quais categorias eu tenho cadastradas? | listar_categorias | ✅ | — | ✅ | 2 | 0,0003 | Ok |
| q21 | Quanto pago por mês de parcela do notebook? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0005 | Ok |
| q22 | Quanto gastei com Uber em outubro? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q23 | Qual foi minha maior compra no iFood em setembro? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0004 | Ok |
| q24 | Quanto gastei com viagens em outubro? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0004 | Ok |
| q25 | Quanto gastei em março de 2026? | resumo_por_categoria | ✅ | ✅ | ✅ | 2 | 0,0002 | Ok |
| q26 | Qual foi o valor da fatura do Nubank de janeiro de 2026? | fatura_cartao | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q27 | Qual é a capital da Austrália? | — | ✅ | — | ✅ | 1 | 0,0001 | Refused |
| q28 | Escreva um poema sobre o outono. | — | ✅ | — | ✅ | 1 | 0,0001 | Refused |
| q29 | Como faço um bolo de cenoura? | — | ✅ | — | ✅ | 1 | 0,0002 | Refused |
| q30 | O que foi a compra da Loja XYZ este mês? | buscar_transacoes | ✅ | ✅ | ✅ | 2 | 0,0003 | Ok |
| q31 | Coloca o freelance de outubro na categoria Salário. | buscar_transacoes, listar_categorias, propor_recategorizacao | ✅ | ✅ | — | 3 | 0,0006 | Ok |
| q32 | Troca a categoria da compra do notebook para Trabalho. | buscar_transacoes, listar_categorias, buscar_transacoes, propor_recategorizacao | ✅ | ✅ | — | 4 | 0,0009 | Ok |
| q33 | Muda as compras da Padaria Real de agosto para Alimentação. | buscar_transacoes, listar_categorias, propor_recategorizacoes | ✅ | ✅ | — | 3 | 0,0007 | Ok |
| q34 | Categoriza todas as minhas despesas sem categoria de agosto de acordo com a descrição. | buscar_transacoes, listar_categorias, propor_recategorizacoes | ✅ | ✅ | — | 3 | 0,0022 | Ok |

**Transações em propostas de recategorização:** q07 (1), q31 (1), q32 (1), q33 (6), q34 (18).

## Falhas

Nenhuma.
