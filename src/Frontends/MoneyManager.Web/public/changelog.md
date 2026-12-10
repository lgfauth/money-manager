# Versão 1.8.0-beta

*Lançamento: 10 de dezembro de 2026*

---

## ✨ Novidades

### 💳 Importar a fatura do cartão em OFX
Agora a fatura do cartão também pode ser importada em OFX, o arquivo que alguns bancos, como o Nubank, oferecem para exportar a fatura. É o formato mais preciso e fica pronto na hora: depois do envio você já cai na revisão, sem esperar a leitura por inteligência artificial. As parcelas indicadas na descrição (por exemplo, "Parcela 9/10") são reconhecidas, o pagamento da fatura anterior fica de fora e as categorias são sugeridas pelas suas compras anteriores.

Como o OFX não informa de quem é cada compra, os gastos de um cartão adicional aparecem junto com os seus: desmarque na revisão o que não for seu. Diferente dos outros formatos, o OFX pode ser enviado antes do fechamento da fatura. Nesse caso, um aviso mostra a data de fechamento e as compras feitas depois podem ser importadas mais tarde, enviando o OFX de novo: o que já entrou aparece como já importado.

---

## 🐛 Correções e melhorias

### 🔤 Acentos corretos no extrato em OFX
Extratos de conta em OFX de alguns bancos, como o Nubank, mostravam letras trocadas no lugar dos acentos (por exemplo, "Pix no CrÃ©dito" em vez de "Pix no Crédito"). Agora as descrições aparecem com os acentos certos. Os arquivos que já funcionavam continuam sendo lidos como antes.

---

# Versão 1.7.0-beta

*Lançamento: 8 de dezembro de 2026*

---

## ✨ Novidades

### ✉️ Confirmação de e-mail
Ao criar sua conta, enviamos um link para confirmar o seu e-mail. Enquanto ele não for confirmado, um aviso no topo das páginas mostra o endereço, quantos dias faltam para confirmar e o botão **Reenviar e-mail**, caso a mensagem não tenha chegado. O link funciona mesmo sem estar logado e, ao abri-lo, o aviso some na hora. Quem já tinha conta também vê o aviso, sem prazo, e recebe o link pelo botão **Enviar link**. Ao trocar o e-mail no **Perfil**, enviamos um novo link para o endereço novo e um aviso para o antigo.

### 📬 Confirmação do e-mail obrigatória após 7 dias
Quem cria a conta tem 7 dias para confirmar o e-mail. Passado esse prazo sem confirmar, o MoneyManager mostra a tela **Confirme seu e-mail** até a confirmação, com os botões **Reenviar e-mail**, **Já confirmei**, **Corrigir e-mail** (para quem digitou o endereço errado, que ganha mais 7 dias) e **Sair**. Seus dados continuam guardados e, assim que o e-mail é confirmado — neste aparelho ou em outro —, tudo volta ao normal sem precisar entrar de novo. Quem já tinha conta antes da confirmação de e-mail não é bloqueado.

### 🔑 Recuperar a senha pelo e-mail
Esqueceu a senha? Na tela de entrada, clique em **Esqueci minha senha** e informe o seu e-mail: enviamos um link, válido por 1 hora, para você criar uma nova senha sozinho. Depois de salvar, é só entrar com a senha nova. Por segurança, os outros aparelhos conectados à sua conta precisam entrar de novo, e você recebe um e-mail avisando que a senha foi alterada.

### 🔔 Lembretes por e-mail nas configurações
Em **Configurações**, o novo cartão **E-mails** permite ligar ou desligar os lembretes que enviamos quando você passa um tempo sem acessar o MoneyManager. Eles vêm ligados e podem ser desligados ou religados a qualquer momento. O aviso de que a conta pode ser excluída por inatividade continua sendo enviado mesmo com os lembretes desligados.

### 📭 Desativar lembretes direto pelo e-mail
Os lembretes de ausência trazem um link para desativá-los: basta abri-lo, mesmo sem estar logado, e os lembretes são desativados na hora, sem precisar entrar na conta. O link vale por 90 dias e pode ser aberto de novo sem problema. Para voltar a receber os lembretes, use o cartão **E-mails** em **Configurações**.

---

## 🐛 Correções e melhorias

### ✏️ Editar transações antigas sem mexer na data
Ao editar uma transação ou compra no cartão com mais de 30 dias, o formulário não deixava salvar por causa da data. Agora, se a data não for alterada, você pode mudar a categoria, a descrição, a conta e as observações normalmente. O limite de 30 dias continua valendo apenas quando você troca a data.

### 🔐 Sessão renovada automaticamente enquanto você usa
Você não é mais levado de volta à tela de login no meio do uso: enquanto está no MoneyManager, a sessão é renovada sozinha, sem perder o que estava fazendo, inclusive no envio de faturas e extratos e nas perguntas ao assistente. Ao abrir o MoneyManager em outra aba ou voltar depois de um tempo, você continua conectado por até 7 dias desde o último uso. Depois de clicar em **Sair**, a sessão é encerrada de vez e é preciso entrar de novo.

---

# Versão 1.6.0-beta

*Lançamento: 3 de dezembro de 2026*

---

## ✨ Novidades

### 🏦 Importar o extrato da conta bancária
Em **Bancos e Contas**, use **Importar extrato** em uma conta corrente, poupança ou de investimento e envie o extrato do banco em OFX, PDF, fotos ou prints da tela (até 10) ou planilha .xlsx. O OFX, exportado pelo site ou aplicativo do banco, é o formato mais preciso e fica pronto na hora; os demais são lidos por inteligência artificial em alguns minutos. No celular dá para fotografar o extrato direto pela câmera.

Antes de qualquer cadastro, você revisa os lançamentos separados em **Novos**, **Possíveis duplicados** (desmarcados, com a transação parecida ao lado) e **Já cadastrados** (que não entram de novo). Dá para corrigir data, descrição, valor, receita ou despesa e categoria. A revisão também compara o saldo final do extrato com o saldo da conta, para você ver se ficou faltando ou sobrando algo, e avisa quando os saldos lidos do extrato não conferem com os lançamentos. Ao confirmar, as transações entram na conta e o saldo é atualizado.

São importados lançamentos de até 93 dias atrás. Contas sincronizadas pelo Open Finance não recebem extrato, porque os lançamentos já chegam pelo banco, e se você vincular a conta depois, o que já foi importado não é duplicado.

### 🔔 Aviso quando o extrato estiver pronto
Enquanto o extrato em PDF, imagens ou planilha é lido, você pode continuar usando o MoneyManager: um ícone no topo da tela mostra as importações em andamento e as que aguardam revisão, e um aviso aparece quando a leitura termina ou falha, com o atalho para revisar.

---

# Versão 1.5.0-beta

*Lançamento: 2 de dezembro de 2026*

---

## ✨ Novidades

### 💬 Assistente financeiro (beta, para assinantes Premium)
Pergunte sobre as suas finanças em linguagem natural, como "quanto gastei com mercado em outubro?" ou "quando vence a fatura do cartão?". O assistente consulta os seus lançamentos, saldos, faturas e categorias e responde com os números calculados pelo MoneyManager, mostrando tabelas e de onde vieram os valores, com um link para ver as transações. A resposta aparece enquanto é escrita, e você vê qual consulta está sendo feita. São algumas perguntas por dia, e o painel mostra quantas ainda restam. No primeiro uso, o assistente explica como os seus dados são usados e pede o seu aceite. Ele pode errar: confira valores importantes. O assistente está sendo liberado aos poucos.

### 🗂️ Conversas salvas e avaliação das respostas do assistente
As conversas com o assistente ficam guardadas: no botão "Conversas" do painel você reabre uma conversa anterior com os textos, as tabelas e os links como apareceram da primeira vez, continua de onde parou, renomeia ou exclui. Em cada resposta, use 👍 ou 👎 para dizer se ela ajudou. No 👎 você pode, se quiser, marcar o motivo e deixar um comentário. Dá para trocar a avaliação depois, e ela continua marcada quando você reabre a conversa. Ao continuar uma conversa, quando precisa de um dado de antes, o assistente consulta de novo os seus lançamentos.

### 🏷️ Assistente muda a categoria de uma transação, com a sua confirmação
Peça ao assistente, por exemplo, "muda a categoria daquele Uber de ontem para Trabalho". Ele encontra a transação e mostra um cartão com a categoria de antes e a de depois, além da data e do valor. Nada muda até você clicar em **Confirmar**; se preferir, clique em **Cancelar**. A proposta vale por 10 minutos. Em compras parceladas no cartão, a nova categoria vale para todas as parcelas, inclusive as que estão em faturas já fechadas ou pagas: só a categoria muda, e o valor, as parcelas e o total das faturas continuam iguais. Se a transação tiver mudado depois da proposta, nada é sobrescrito. Ao reabrir a conversa, o cartão continua mostrando se a mudança foi aplicada, cancelada ou expirou. Em pedidos com muitas transações, o assistente propõe até 18 mudanças por resposta e avisa quantas ficaram de fora: depois de confirmar, é só pedir de novo para continuar.

### 📋 Mudar a categoria de várias transações de uma vez
Peça, por exemplo, "coloque as compras do iFood de novembro em Alimentação" ou "categorize as transações sem categoria do cartão". O assistente mostra um único cartão com a lista: a data, o valor e a categoria de antes e de depois de cada transação. Desmarque o que não quiser mudar e clique em **Confirmar selecionadas**. Cada linha mostra o resultado: alterada, não alterada (com o motivo, por exemplo uma fatura já fechada) ou não selecionada. Se uma transação não puder mudar, as outras continuam. Nada muda antes da confirmação, a proposta vale por 10 minutos e o resultado continua visível ao reabrir a conversa.

---

## 🐛 Correções e melhorias

### 🗑️ Excluir a conta agora apaga todos os seus dados
Ao excluir sua conta, o MoneyManager passa a apagar tudo o que guardava sobre você: além de contas, transações, categorias, orçamentos e recorrentes, também são apagados cartões de crédito, faturas e compras no cartão, bancos conectados, assinatura, configurações de saúde financeira, patrimônio, histórico mensal, preferências e relatos enviados. Antes, parte desses dados ficava guardada mesmo depois da exclusão.

### 🔢 Contagem e aviso antes de excluir a conta mostram tudo
O total de registros mostrado antes da exclusão passa a somar todos os dados que serão apagados, e não só contas, transações, categorias, orçamentos e recorrentes. O aviso da página de perfil também passa a listar tudo o que é excluído, inclusive as conversas com o assistente.

### 🏦 Compartilhamento com os bancos é encerrado ao excluir a conta
Ao excluir sua conta, o MoneyManager tenta encerrar o compartilhamento de dados (Open Finance) de cada banco conectado antes de apagar as conexões. Se não for possível encerrar algum deles, a exclusão continua normalmente e seus dados são apagados mesmo assim.

### 🔒 Sessão encerrada por completo ao excluir a conta
Depois de excluir a conta, o acesso que estava aberto no navegador é encerrado também no servidor e deixa de funcionar na hora, sem esperar expirar.

---

# Versão 1.4.0-beta

*Lançamento: 11 de novembro de 2026*

---

## ✨ Novidades

### 🔁 Fatura conferida com os totais e relida automaticamente
Depois de ler a fatura, o MoneyManager compara a soma dos lançamentos de cada titular com o total que a própria fatura mostra para ele, e a soma de todos com o total de lançamentos da fatura. Se não bater, a fatura é relida automaticamente antes de chegar até você, sem precisar enviá-la de novo. Se mesmo assim houver diferença, a revisão mostra um aviso com os valores do titular que não confere, para você checar antes de importar.

---

## 🐛 Correções e melhorias

### 🧮 Total da revisão considera só os titulares escolhidos
Ao revisar uma fatura com vários titulares, a comparação de valores agora usa o total que a fatura mostra para os titulares que você escolheu, e não o da fatura inteira. Escolhendo só o seu titular, a diferença deixa de aparecer quando os lançamentos conferem. Cada titular também mostra o total impresso na fatura e avisa quando a soma dos lançamentos é diferente.

### 📅 Importação da fatura Nubank não falha mais pelas datas
Faturas que mostram as datas com o mês escrito, como **16 NOV 2026** ou **09 OUT** (caso da Nubank), às vezes falhavam com a mensagem "Não foi possível identificar o mês da fatura". Agora essas datas são reconhecidas e a fatura segue para a revisão normalmente.

### 💬 Avisos da leitura da fatura em português
Os avisos que a leitura da fatura mostra na revisão agora aparecem sempre em português e só quando algo pode ter ficado errado ou faltando. Mensagens de confirmação, como "o subtotal confere", não aparecem mais como aviso.

### 📆 Parcelas de próximas faturas ficam de fora
Faturas que listam as parcelas que ainda vão vencer (como a seção "Compras parceladas – próximas faturas" do Itaú) não trazem mais essas parcelas para a importação. Entram só os lançamentos da fatura enviada.

### 👥 Lançamentos de faturas com vários titulares ficam com o titular certo
Em faturas longas com mais de um titular, como as do Itaú, os lançamentos que continuavam em outra coluna ou página às vezes iam para "Titular não identificado" ou para a pessoa errada. Agora a leitura segue cada bloco da fatura até o seu subtotal, e o repasse de IOF das compras internacionais entra como lançamento do titular, na data de fechamento.

---

# Versão 1.3.0-beta

*Lançamento: 10 de novembro de 2026*

---

## ✨ Novidades

### 🧾 Importe a fatura do cartão de crédito
Agora você pode cadastrar os lançamentos de uma fatura fechada de uma só vez. Em **Bancos e Contas** ou na página de faturas do cartão, toque em **Importar fatura** e envie o PDF, fotos ou prints da fatura (direto da câmera, no celular) ou a planilha .xlsx do banco. Se você tiver só um cartão disponível, ele já vem escolhido. A leitura é feita por inteligência artificial e você pode continuar usando o MoneyManager enquanto ela acontece.

### ✅ Você revisa antes de cadastrar
Quando a leitura termina, você confere cada lançamento: escolhe de quais titulares importar, corrige data, descrição, valor, parcelas e categoria, e marca só o que deve entrar. Alertas explicam o que precisa de atenção, como compras repetidas ou fora do período de 60 dias. Os totais são comparados com o valor da fatura, e nada é cadastrado até você confirmar.

### 🏷️ Lançamentos importados já vêm com categoria
Cada lançamento da fatura chega à revisão com uma das suas categorias de despesa. Se você já categorizou antes uma compra com a mesma descrição, a mesma categoria é usada de novo; senão, a leitura sugere a que mais combina. Você pode trocar qualquer uma antes de importar.

### ✨ Categorias padrão em um clique
Em **Categorias**, o botão **Criar categorias padrão** cadastra uma lista pronta de categorias de receitas e despesas, que você pode editar depois. Só entram as que você ainda não tem. Se você ainda não tiver categorias ao revisar uma fatura importada, o mesmo botão aparece na revisão e já aplica as categorias sugeridas aos lançamentos.

### 💾 Continue a revisão depois
Você pode sair da revisão no meio do caminho e voltar mais tarde sem perder o que já fez: titulares escolhidos, lançamentos marcados e correções continuam lá, mesmo se a página for recarregada. As alterações ficam guardadas só neste navegador e são apagadas ao importar, descartar ou sair da conta. Se quiser recomeçar, use **Desfazer alterações**.

### 🔔 Acompanhe a importação de qualquer tela
Enquanto a fatura é lida, um ícone no topo da tela mostra as importações em andamento e as que esperam sua revisão. Quando a leitura termina, um aviso aparece onde você estiver, com o atalho para revisar. No mesmo ícone, ou em **Importações de fatura**, na seção de cartões de **Bancos e Contas**, você vê as 20 mais recentes e volta a qualquer uma delas.

### 💳 Disponível para cartões cadastrados manualmente
Cartões sincronizados pelo Open Finance já recebem as compras automaticamente, por isso a importação fica disponível apenas para os demais cartões. Quando a importação não estiver disponível (nenhum cartão cadastrado ou apenas cartões sincronizados), a tela explica o motivo.

---

## 🐛 Correções e melhorias

### 🔐 Bancos e Contas não encerra mais a sua sessão
Se a chave do Banco MCP tivesse expirado ou sido revogada, abrir **Bancos e Contas** te desconectava do MoneyManager. Agora você continua conectado. Se você tem bancos conectados, a página avisa que a chave expirou e pede uma nova; se não tem, nenhum aviso aparece.

### 🔑 Aviso de API key do Banco MCP sem uso
Se você desconectou todos os bancos mas a sua API key do Banco MCP continua salva e válida, **Bancos e Contas** agora avisa. Você escolhe entre **Remover chave**, para apagá-la do MoneyManager, ou **Vincular contas**, para conectar seus bancos de novo.

### 📅 Data da compra mantida ao editar transação do cartão
Ao editar uma compra do cartão de crédito, o campo de data vinha com o dia anterior e, ao salvar, a compra recuava um dia — mesmo quando você mudava só a descrição ou a categoria. Agora a data aparece e é salva no dia certo. Compras que já tiveram a data alterada por esse problema precisam ser corrigidas manualmente.

### 🗓️ Datas no dia certo em cartões, faturas, transações e recorrências
Várias telas mostravam as datas um dia antes: uma compra do dia 22 aparecia como dia 21, e o fechamento do dia 3 como dia 2. Agora aparecem no dia cadastrado a data das compras, o fechamento, o vencimento e o pagamento das faturas (página da fatura, lista de faturas, cartão em Bancos e Contas e lista de compras do cartão), a data das transações e a próxima e a última ocorrência das recorrências.

### 💰 Data inicial da Saúde Financeira no dia de hoje
Ao configurar a Saúde Financeira à noite (depois das 21h), a data do saldo inicial já vinha preenchida com o dia seguinte. Agora ela vem com a data de hoje.

### 🧾 Aviso correto quando a leitura de faturas está indisponível
Quando o serviço de leitura por inteligência artificial estava fora do ar por um problema de configuração do MoneyManager, a importação de fatura pedia que você verificasse o arquivo, mesmo com o arquivo correto. Agora o aviso explica que o serviço de leitura está indisponível no momento. O mesmo vale para a leitura de comprovantes.

---

# Versão 1.2.2-beta

*Lançamento: 4 de novembro de 2026*

---

## 🐛 Correções e melhorias

### 🧾 Leitura de comprovantes por foto voltou a funcionar
Ao enviar a foto de um comprovante ou boleto, a análise falhava e nenhum dado era preenchido. Agora a descrição, o valor, a data e a categoria voltam a ser preenchidos automaticamente. Se a imagem não puder ser analisada, aparece um aviso claro.

### 📅 Data do comprovante sem erro ao salvar
Quando o comprovante não mostrava a data, ou ela era lida errada, o formulário vinha com uma data antiga (como 01/01/2025) e não deixava salvar. Agora, se a data lida for futura ou tiver mais de 30 dias, o formulário já vem com a data de hoje — é só conferir e confirmar.

---

# Versão 1.2.1-beta

*Lançamento: 31 de outubro de 2026*

---

## 🐛 Correções e melhorias

### 🔑 Troca de senha funcionando
Alterar a senha no perfil sempre falhava dizendo que a nova senha e a confirmação não conferiam, mesmo com os dois campos iguais. Agora a troca funciona normalmente, e o formulário já avisa as regras da senha: pelo menos 12 caracteres, com letra maiúscula, número e caractere especial. As mesmas regras aparecem no cadastro.

### 🔒 Senhas fora do endereço da página
Se a tela de login, cadastro, perfil ou conexão bancária fosse enviada antes de terminar de carregar, senhas e chaves podiam aparecer no endereço da página. Esse risco foi eliminado.

### 🚪 Senha incorreta não encerra mais a sessão
Errar a senha ao alterar a senha ou o e-mail, ou ao excluir a conta, desconectava você do sistema. Agora aparece apenas o aviso de senha incorreta. No login, o aviso também passa a ser o correto, em vez de "sessão expirada".

---

# Versão 1.2.0-beta

*Lançamento: 14 de outubro de 2026*

---

## ✨ Novidades

### 📊 Página de Relatórios renovada e mais precisa
- **Compras no cartão entram nos relatórios**, cada uma na sua categoria — antes só o pagamento da fatura aparecia, como um único gasto sem categoria.
- **Competência ou caixa:** escolha se as compras no cartão contam na data de cada parcela (competência, padrão) ou na data em que a fatura é paga (caixa).
- **Sem contagem em dobro:** transferências entre suas próprias contas e pagamentos de fatura não são mais somados como receita ou despesa.
- **Comparação com o período anterior** em todos os indicadores, sempre com o mesmo número de dias (ex.: 1 a 13 deste mês contra 1 a 13 do mês passado).
- Novas seções: evolução mensal, fluxo diário com o saldo real das contas dia a dia, categorias de despesas e receitas com média mensal e orçado vs. realizado, entradas e saídas por conta, gastos por cartão, parcelas futuras e maiores despesas do período.
- Um aviso explica como os números foram apurados (lançamentos sem categoria, compras pendentes, transferências e outras moedas).

### 🏠 Dashboard renovado
- **Patrimônio líquido de verdade:** o saldo das contas menos o que você deve nas faturas do cartão. Antes, três indicadores mostravam o mesmo valor.
- **Receitas e despesas do mês** com os mesmos números da página de Relatórios (incluindo compras no cartão) e comparação com o mesmo período do mês anterior.
- **Próximos vencimentos:** faturas a pagar, com destaque para as vencidas, e as recorrências dos próximos 15 dias.
- **Despesas do mês por categoria** com o uso do orçamento de cada uma.
- **Uso dos cartões:** quanto do limite está comprometido e o valor da fatura atual de cada cartão.
- Fluxo diário do mês com o saldo real das contas e saldos por conta no visual padrão do app, inclusive no tema claro.

---

## 🐛 Correções e melhorias

### 📅 Datas e transferências nas transações recentes
As transações recentes do dashboard podiam aparecer com um dia a menos, e transferências entre suas contas eram exibidas como despesa. Agora a data é a do lançamento e transferências aparecem sem sinal.

### 🏦 Transações do banco que não chegavam
A sincronização com o Open Finance passou a consultar uma janela maior de dias, para pegar transações que o banco publica com atraso. No cartão de crédito, compras que chegavam só perto do fechamento da fatura agora são importadas normalmente.

### 🕐 Compras pendentes na fatura aberta
Compras do cartão ainda não confirmadas pelo banco agora aparecem na fatura aberta e são atualizadas automaticamente quando o banco as confirma. Se o banco cancelar a pré-autorização, a compra é removida.

### 💳 Pagamento de fatura lançado como dívida
O pagamento da fatura anterior, informado pelo banco no extrato do cartão, era importado como uma nova compra e aumentava a fatura. Agora ele é ignorado na importação, e os lançamentos desse tipo que já tinham sido importados são removidos na próxima sincronização.

### ⚡ Relatórios mais rápidos
- O relatório passou a buscar os dados em paralelo e a carregar apenas as compras no cartão que realmente afetam o período escolhido.
- Ao trocar o período ou alternar entre competência e caixa, o relatório anterior continua na tela enquanto o novo é calculado, sem voltar para a tela de carregamento.

### 📋 Próximos vencimentos mais enxutos
O bloco de próximos vencimentos do dashboard agora mostra no máximo 8 itens, priorizando as faturas. Quando houver mais, um atalho leva à lista completa de faturas ou de recorrências.

### 🔄 Relatórios e dashboard sempre atualizados
Depois de lançar, editar ou excluir transações, contas, cartões, categorias, orçamentos ou recorrências, os relatórios e o dashboard agora refletem a mudança na hora. Antes, a página de Relatórios podia levar alguns minutos para mostrar o lançamento novo.

---

# Versão 1.1.3-beta

*Lançamento: 04 de setembro de 2026*

---

## ✨ Novidades

### 🔎 Filtros na fatura do cartão e busca por categoria
- A aba **Transações de Cartão** ganhou os mesmos filtros já disponíveis nas transações de conta: tipo (compra/estorno), cartão e período (de/até).
- Em ambas as abas de transações (conta e cartão), agora também é possível filtrar por **categoria**.

---

## 🐛 Correções e melhorias

### 💳 Fatura de cartão sem transações vinculadas
Corrigido um problema em que a fatura de um cartão (alimentado manualmente ou via Open Finance) podia exibir o valor total e as datas corretas, mas aparecer sem nenhuma transação associada. A causa era uma corrida entre a correção do dia de fechamento do cartão a partir dos dados do banco e a importação das transações do período — agora a correção acontece sempre antes, e as sincronizações seguintes realinham automaticamente transações que ainda estivessem presas na fatura errada.

### 📱 Botões cortados no celular
Corrigido o vazamento dos botões de ação no layout mobile (Saúde Financeira e outras telas), que ficavam parcialmente fora da tela e exigiam arrastar para o lado para ver o resto do conteúdo. Os botões agora quebram para a linha de baixo quando não cabem lado a lado.

### 💳 Fatura paga no banco não fechava no app
A sincronização com o banco só verificava a fatura em aberto — se você pagasse uma fatura antiga diretamente no banco (fora do MoneyManager), ela podia ficar presa como "fechada" ou "vencida" para sempre. Agora, a cada sincronização, o sistema também confere o status de pagamento das faturas fechadas junto ao Open Finance e marca automaticamente como paga quando o banco confirma a quitação.

---

# Versão 1.1.2-beta

*Lançamento: 15 de julho de 2026*

---

## ✨ Novidades

### 🔄 Recalcular a Saúde Financeira na hora
A página de **Saúde Financeira** agora tem um botão **Recalcular agora**. Ajustou a categoria de algum lançamento do mês passado? É só clicar e o sistema refaz o cálculo do score, das métricas e das projeções na hora — sem esperar a próxima virada de mês. 🎯

---

## 🐛 Correções e melhorias

### 📅 Saúde Financeira usa o mês anterior como referência
O cálculo do score passou a usar sempre o **mês anterior (período já fechado)** como referência, em vez do mês corrente. Assim as métricas deixam de oscilar com leituras parciais de um mês ainda em andamento e refletem um retrato mais fiel da sua situação. Quando o mês anterior não tem renda confirmada, a página explica que o score ainda não é calculável, mas continua mostrando os saldos dos seus baldes.

### 🧭 Breadcrumbs em português e com os links certos
- A trilha de navegação da Saúde Financeira agora mostra **"Saúde Financeira"** em vez de "Financial-health".
- Nas faturas de cartão, a trilha passou a exibir **"Bancos e Contas"** (antes "Cartões"), com o link apontando para a página correta.

### 💳 Compra no cartão em fatura fechada e paga no mesmo dia
Corrigido o lançamento de compras de cartão quando a fatura já estava fechada e paga no mesmo dia da compra — a transação agora entra na fatura correta sem inconsistências.

### 🏦 Sincronização com o banco mais confiável
- As buscas no Open Banking passam a ser feitas sempre em **D-2**, evitando atrasos e lacunas nos dados recém-postados pelo banco.
- Corrigimos a **execução do agendamento** das sincronizações automáticas para os bancos conectados, deixando as atualizações periódicas mais estáveis.
- Adicionamos um **overlay de carregamento** na etapa de estratégia de dados do assistente de conexão, evitando cliques duplicados enquanto a operação é processada.

### 🔧 Ajustes técnicos
- Corrigido o CORS em alguns endpoints de atualização (PATCH).

---

# Versão 1.1.1-beta

*Lançamento: 04 de julho de 2026*

---

## ✨ Novidades

### 🏷 Categorização automática das transações do banco (Open Banking)
As transações importadas do seu banco agora chegam **já categorizadas**! 🎉 O Open Finance envia junto com cada transação a categoria identificada pelo próprio banco — e o MoneyManager passa a usar essa informação automaticamente, sem você precisar mexer em nada.

**Como funciona:**
- Ao conectar seu **primeiro banco**, suas categorias são atualizadas para o **padrão Open Banking**: mais de 120 categorias organizadas por grupos (Moradia, Transporte, Saúde, Supermercado, Alimentos e bebidas, Renda, Investimentos e muito mais), cada grupo com sua própria cor. 🎨
- A partir daí, **toda transação sincronizada** (de conta ou cartão) recebe a categoria correspondente automaticamente.
- Transações que o banco não conseguir classificar caem na categoria **"Outros"** — e você pode reclassificá-las manualmente quando quiser.
- Suas transações **antigas** também são beneficiadas: as que estavam sem categoria são ajustadas automaticamente nas próximas sincronizações.

**O que acontece com as minhas categorias atuais?**
Na primeira conexão de banco, as categorias antigas são substituídas pelo novo padrão — isso é necessário para a categorização automática funcionar. Suas transações já categorizadas **não são alteradas**. E você continua livre para criar novas categorias personalizadas ou excluir as que não quiser usar. ✂️

_Dica: se você excluir uma categoria do padrão Open Banking, as próximas transações daquele tipo passam a entrar em "Outros"._

---

### Feedbacks

Encontrou algo estranho na categorização? Nos mande um alou pelo sistema de report — seu feedback ajuda a melhorar o produto para todo mundo! 💬

---

# Versão 1.1.0-beta

*Lançamento: 03 de julho de 2026*

---

## ✨ Novidades

### ⭐ Conta Premium — fase de testes aberta!
Chegou o **MoneyManager Premium**! Ele estreia em **período de teste**: durante esta fase, o acesso é liberado manualmente pela nossa equipe, sem nenhuma cobrança, para colhermos feedback antes da abertura oficial.

Como funciona nesta fase:
- O acesso premium é concedido pela equipe por um período determinado — depois é só usar normalmente.
- Um novo ícone de **estrela** ⭐ no topo da tela mostra se o seu premium está ativo. Passe o mouse (ou toque) para conferir o status.
- Quando o período termina, sua conta volta ao plano gratuito automaticamente — nada quebra, nenhum dado é perdido.

E o que o premium libera? A grande estrela desta versão. 👇

---

### 🏦 Sincronização automática com seu banco (Open Banking)
Cansado de digitar transação por transação? Nós também. Agora usuários premium podem **conectar suas contas bancárias e cartões de crédito** ao MoneyManager via **Open Finance Brasil**, usando a API do **Banco MCP**, e deixar que o sistema se atualize sozinho. 🤖

**O que é sincronizado automaticamente:**
- **Transações** das contas conectadas, importadas direto do banco — sem duplicar nada, mesmo que a mesma transação apareça em várias sincronizações.
- **Saldo das contas**, ajustado para bater com o valor real do banco.
- **Compras no cartão de crédito**, lançadas direto na fatura correspondente.
- **Dados do cartão**: limite total, limite disponível, bandeira, dia de vencimento e de fechamento — tudo atualizado a partir do banco.
- **Fatura aberta do cartão**: valor total e data de vencimento, direto da fonte.

**Quando sincroniza:**
- Automaticamente, **4 vezes ao dia** (2h, 9h, 14h e 20h, horário de Brasília).
- Ou na hora que você quiser, pelo botão **atualizar agora** 🔄 de cada banco conectado.

**Assistente de conexão passo a passo**
Conectar seu banco é guiado do início ao fim:
1. **Chave de API** — um guia dentro do próprio assistente explica como criar sua conta no Banco MCP, conectar seus bancos por lá (com autorização pelo app do próprio banco, sem compartilhar senhas) e gerar sua chave. A chave fica **criptografada** em nossos servidores. 🔐
2. **Escolha do banco** — selecione qual das suas conexões do Banco MCP deseja vincular.
3. **Mapeamento** — associe cada conta e cartão do banco às contas e cartões que você já tem no MoneyManager.
4. **Estratégia de dados** — decida o que fazer com seus lançamentos manuais existentes:
   - **Coexistência** 🤝 — mantém tudo o que você já lançou e importa do banco apenas a partir de uma data de corte (que você escolhe).
   - **Começar do zero** 🧹 — limpa os lançamentos antigos das contas mapeadas e deixa o banco ser a fonte da verdade.
5. **Pronto!** A primeira sincronização é disparada na hora.

**Controle total, sempre:**
- Desvincule uma conta ou cartão específico sem derrubar o resto da conexão.
- Desconecte um banco inteiro quando quiser — o consentimento é revogado no Open Finance.
- Se sua chave de API expirar, o sistema avisa e pede uma nova — sem refazer toda a configuração.

_Importante: o Banco MCP é um serviço de terceiros contratado diretamente por você (o plano com acesso à API custa R$ 29,90/mês, pago ao Banco MCP). O MoneyManager Premium dá acesso à integração._

---

### 🗂 Nova página "Bancos e Contas"
As páginas de **Contas** e **Cartões de Crédito** se uniram em um só lugar: a nova seção **Bancos e Contas** no menu lateral. Nela você:
- Gerencia contas e cartões lado a lado, como sempre.
- Vê quais estão **vinculados a um banco** conectado, com o logo da instituição e há quanto tempo foi a última sincronização.
- Acompanha um **banner no Dashboard** com o resumo das conexões: quantos bancos estão conectados e quando foi a última atualização.

Os links antigos continuam funcionando — eles redirecionam automaticamente para a nova página. 😉

---

## Como começar a usar

1. Com o premium ativo (coroa preenchida no topo ⭐), acesse **Bancos e Contas** no menu lateral.
2. Clique para conectar seu banco e siga o assistente — ele guia desde a criação da conta no Banco MCP até o mapeamento das suas contas.
3. Escolha sua estratégia de dados (coexistência ou começar do zero) e confirme.
4. Pronto! A primeira sincronização acontece na hora, e a partir daí seus saldos, transações e faturas se mantêm atualizados sozinhos. ✨

---

### Feedbacks

Se tiver alguma dúvida, dificuldade, sugestão ou reclamação, não pense duas vezes, nos mande um alou pelo sistema de report ou mande um alou para o desenvolvedor!

---

# Versão 1.0.4-beta

*Lançamento: 17 de junho de 2026*

---

## ✨ Novidades

### Saúde Financeira
Uma nova seção foi adicionada ao sistema para acompanhar sua evolução financeira de forma estruturada, com base em dois frameworks consagrados: a **Regra 50-30-20** (Elizabeth Warren) e o movimento **FIRE** (Financial Independence, Retire Early — Independência Financeira, Aposentadoria Antecipada).

A funcionalidade é dividida em três áreas:

**Configuração de metas**
Escolha entre quatro perfis de agressividade — Conservador 🐢, Moderado 🦊, Agressivo FIRE 🐇 ou Personalizado ⚙ — e ajuste os parâmetros conforme sua realidade. Cada perfil define as porcentagens de aporte, controle de gastos, reserva de emergência e prazo para independência financeira.

**Patrimônio (baldes)**
Declare os dois baldes de investimento que o sistema irá rastrear:
- **Reserva de emergência** — montante reservado para cobrir imprevistos (meta: meses de gastos × multiplicador configurado).
- **Investimentos FIRE** — patrimônio acumulado para independência financeira (meta: renda mensal × multiplicador configurado).

Cada balde recebe um saldo inicial de referência, uma taxa de rendimento anual esperada e as categorias de transação que correspondem a aportes naquele destino (por exemplo, "XP Investimentos" → FIRE).

**Score mensal**
Um painel com quatro métricas calculadas sobre o mês atual:
1. **Aporte mensal** — quanto você está investindo em relação à meta de poupança.
2. **Reserva de emergência** — progresso do saldo acumulado em relação ao colchão ideal.
3. **Meta FIRE** — distância do patrimônio necessário para a independência financeira.
4. **Controle de gastos** — se suas despesas totais estão dentro do limite configurado.

Cada métrica exibe um indicador de situação (no caminho certo / em risco / fora da meta) e um score geral de 0 a 100 pontos é calculado com base nos quatro indicadores ponderados.

O painel também exibe uma **projeção**: com base no aporte mensal atual, o sistema estima em quantos meses você atingirá sua meta FIRE.

---

### Check-in mensal e banner de notificação

No primeiro dia de cada mês, o sistema gera automaticamente um resumo do mês anterior para cada balde configurado, com saldo estimado, contribuições rastreadas e rendimento estimado. O sistema usa a soma das transações nas categorias mapeadas para calcular os aportes, sem precisar de nenhuma ação do usuário.

Um **banner de notificação** é exibido no dashboard ao entrar no sistema quando há um resumo pendente de confirmação. A partir dele você pode:
- **Fazer check-in** — informar os saldos reais nas corretoras para aumentar a precisão das projeções.
- **Ignorar este mês** — dispensar a notificação sem fazer check-in; o sistema continuará usando a estimativa.
- **Fechar** — ocultar o banner apenas até o próximo login.

O check-in é **opcional**: se não for realizado, as projeções seguem funcionando com base nos valores estimados.

---

## Como começar a usar

1. Acesse a seção **Saúde Financeira** no menu lateral.
2. Escolha seu perfil de agressividade ou configure os parâmetros manualmente.
3. Declare o saldo atual da sua reserva de emergência e dos seus investimentos FIRE.
4. Mapeie suas categorias de investimento existentes para cada balde.
5. Pronto — o score e as projeções já estarão disponíveis. A partir do mês seguinte, o sistema rastreará os aportes automaticamente.

_P.S.: As categorias que serão mapeadas precisam ser categorias de despesas._

---

# Versão 1.0.3-beta

*Lançamento: 27 de maio de 2026*

---

## ✨ Novidades

### Privacidade visual de valores monetários
Foi adicionada uma nova funcionalidade para proteger valores financeiros exibidos na tela em ambientes compartilhados. Agora, ao entrar no sistema, os valores monetários são exibidos com os números ofuscados por padrão. Um botão com ícone de olho no topo da interface permite alternar rapidamente entre ocultar e revelar os valores durante a navegação.

Junto desta entrega, os gráficos financeiros do Dashboard e da página de Relatórios foram ajustados para manter o funcionamento correto após a ofuscação de valores e remover os gráficos baseados em TradingView.

A ofuscação foi aplicada nos principais pontos de visualização financeira, incluindo:
- Saldos de contas e cartões.
- Valores de transações e recorrências.
- Totais e indicadores em relatórios, orçamentos e dashboards.
- Valores monetários em listagens e gráficos.

Também foram aplicados os seguintes ajustes de gráficos:
- Dashboard: mantido o gráfico Receita vs Despesas com nova base (soma dos saldos de contas vs despesas acumuladas do mês).
- Dashboard: removidos os gráficos Saldo acumulado e Receitas e Despesas (6 meses).
- Dashboard: adicionado o gráfico Limite vs Despesas (despesas de cartões de crédito vs limite disponível).
- Relatórios: mantido Receita vs Despesas, ajustado para a mesma base de dados do Dashboard e exibido em gráfico de linha.

---

# Versão 1.0.2-beta

*Lançamento: 14 de maio de 2026*

---

## ✨ Novidades

### Estorno em transações de cartão de crédito
Agora é possível registrar estornos diretamente no formulário de lançamento de cartão de crédito. Um seletor **Compra / Estorno** foi adicionado ao topo do formulário. Ao selecionar Estorno:
- O campo de parcelas e a opção de fatura corrente são ocultados (estorno é sempre em parcela única).
- Todas as categorias ficam disponíveis para seleção, não apenas as de despesa.
- O valor é registrado como negativo na fatura, reduzindo automaticamente o total a pagar e liberando o limite do cartão.
- Na listagem de transações, estornos aparecem em **verde** com o prefixo `+`, diferenciando visualmente das compras comuns.

---

## 🐛 Correções

### Modal de comprovante — botões não fechavam o formulário
Os botões **X** (fechar) e **Cancelar** do modal de confirmação de comprovante não estavam encerrando o modal. O mesmo problema ocorria após um cadastro bem-sucedido, fazendo com que o modal permanecesse aberto na tela. A causa era uma referência instável à função de callback que reabre o modal involuntariamente a cada re-render. Corrigido estabilizando a referência com `useCallback` no layout.

### FAB de câmera sobreposto ao botão de nova transação
O botão flutuante de câmera estava posicionado diretamente acima do botão **+** de nova transação, ocultando-o parcialmente. Os dois botões agora ficam lado a lado na mesma altura, garantindo visibilidade e acesso simultâneo a ambas as ações.

---

# Versão 1.0.1-beta

*Lançamento: 11 de maio de 2026*

---

## ✨ Novidades

### Leitura de comprovantes por câmera
Novo botão flutuante com ícone de câmera disponível na tela principal (somente mobile). Ao tocar, a câmera traseira é aberta diretamente para capturar um comprovante. A imagem é enviada para análise por inteligência artificial, que extrai automaticamente descrição, valor, data, tipo de transação e categoria sugerida. Um formulário pré-preenchido é exibido para revisar e confirmar antes de salvar.

---

## 🐛 Correções

### Formulário do comprovante — layout e usabilidade
O formulário de confirmação do comprovante foi reescrito para seguir o mesmo padrão visual dos demais formulários de transação. Ajustes incluem:
- Campo de valor agora usa a máscara monetária brasileira (R$) em vez de campo numérico simples.
- Seletores de categoria, conta e cartão agora exibem o nome da opção selecionada em vez do ID interno.
- Seletor de tipo (Despesa/Receita) e seletor de modo de pagamento (Conta/Cartão) passaram a usar o controle de pills segmentado, igual aos outros formulários.
- Botão **Cancelar** agora fecha o modal corretamente.

### Compressão automática de imagens
Imagens com mais de 3,5 MB são automaticamente comprimidas e redimensionadas (máx. 1920px) antes do envio, evitando o erro de limite de tamanho da API de análise.

---

## 🔧 Melhorias técnicas

- Criado componente `src/components/ui/form.tsx` com os primitivos `Form`, `FormField`, `FormControl`, `FormItem`, `FormLabel`, `FormMessage` (padrão shadcn/ui).
- Adicionada validação de chave de API Anthropic no início de cada requisição, com mensagem de erro clara quando a variável de ambiente não está configurada.
- Adicionada dependência `Microsoft.Extensions.Http` ao projeto `MoneyManager.Infrastructure` para suporte ao `IHttpClientFactory`.

---

# Nova versão 1.0.0-beta

*Lançamento: 07 de maio de 2026*

---

## ✨ Novidades

### Orçamentos — Copiar de mês anterior
Agora é possível copiar um orçamento cadastrado em qualquer mês passado para o mês atual ou um mês futuro. O botão **"Copiar de outro mês"** foi adicionado ao topo da página de Orçamentos. Ao clicar, selecione o mês de origem e confirme — os limites de cada categoria serão replicados, permitindo que você ajuste apenas o que for necessário.

### O que há de novo
Esta tela que você está lendo agora! Um acesso rápido ao histórico de versões e novidades do sistema, disponível no menu lateral.

---

## 🐛 Correções

### Transação recorrente sem data final
Corrigido erro que impedia o cadastro de transações recorrentes quando a data final não era informada. Agora é possível registrar recorrências com prazo indeterminado sem nenhum erro de validação.

---

## 🔧 Melhorias técnicas

- Adicionado conversor de `DateTime?` no pipeline JSON da API para aceitar strings vazias como `null`, evitando erros de desserialização no frontend.
- Novos testes unitários para o serviço de orçamentos cobrindo os cenários da funcionalidade de cópia (`CopyAsync`).
