using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using NSubstitute;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantRecategorizationScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class ProposeRecategorizationsToolTests
{
    private static readonly string ConversationId = NewId();
    private static readonly string MessageId = NewId();

    // Um teto por teste, como o loop cria um por pergunta
    private readonly AssistantProposalBudget _budget = new(AssistantProposalBudget.DefaultLimit);
    private readonly AssistantRecategorizationScenario _scenario = new();

    private ToolContext Context => new(UserId) { ConversationId = ConversationId, MessageId = MessageId, ProposalBudget = _budget };

    private static object Group(Category category, params string[] transactionIds)
        => new { novaCategoriaId = category.Id, transacaoIds = transactionIds };

    private Task<AssistantToolResult> RunAsync(object[] groups, ToolContext? context = null)
        => RunJsonAsync(AssistantToolScenario.Args(new { grupos = groups }), context);

    private Task<AssistantToolResult> RunJsonAsync(System.Text.Json.JsonElement arguments, ToolContext? context = null)
        => new ProposeRecategorizationsTool(_scenario.UnitOfWork, Time, new ProposeRecategorizationsToolValidator())
            .ExecuteAsync(context ?? Context, arguments, CancellationToken.None);

    private void AssertNothingWritten()
    {
        Assert.Empty(_scenario.Actions);
        _scenario.UnitOfWork.Transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
        _scenario.UnitOfWork.CreditCardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task ExecuteAsync_WithValidGroups_ShouldCreateOnePendingBatchWithoutChangingTransactions()
    {
        // Arrange: duas transações de conta para Transporte e uma compra de cartão para Casa
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var home = _scenario.AddCategory(UserId, "Casa");
        var account = _scenario.AddAccount(UserId);
        var uber = _scenario.AddTransaction(UserId, account, null, description: "UBER *TRIP");
        var metro = _scenario.AddTransaction(UserId, account, null, amount: 5.30m, description: "METRO SP");
        var fridge = _scenario.AddCardPurchase(UserId, null, installments: 3)[0];

        // Act
        var result = await RunAsync([Group(transport, uber.Id, metro.Id), Group(home, fridge.Id)]);

        // Assert: uma única proposta de lote, pendente, ligada à resposta
        Assert.False(result.IsError);
        var action = Assert.Single(_scenario.Actions);
        Assert.Same(action, result.PendingAction);
        Assert.Equal(AssistantPendingActionType.RecategorizeBatch, action.Type);
        Assert.Equal(AssistantPendingActionStatus.Pending, action.Status);
        Assert.Equal(ConversationId, action.ConversationId);
        Assert.Equal(MessageId, action.MessageId);
        Assert.Equal(_scenario.Now.AddMinutes(10), action.ExpiresAt);

        // Assert: os itens na ordem pedida, com o antes e o depois
        Assert.Equal([uber.Id, metro.Id, fridge.Id], action.Items.Select(item => item.Payload.TransactionId));
        Assert.All(action.Items, item => Assert.Equal(AssistantRecategorizationItemStatus.Pending, item.Status));
        Assert.All(action.Items, item => Assert.Equal("Sem categoria", item.Payload.FromCategoryName));
        Assert.Equal("Transporte", action.Items[1].Payload.ToCategoryName);
        Assert.Equal(5.30m, action.Items[1].Payload.Amount);
        Assert.Equal(AssistantTransactionSource.Card, action.Items[2].Payload.Source);
        Assert.Equal(3, action.Items[2].Payload.Installments);
        Assert.Equal(home.Id, action.Items[2].Payload.ToCategoryId);

        // Assert: nada foi alterado e o teto foi consumido pelos três itens
        Assert.All(_scenario.Transactions, transaction => Assert.Null(transaction.CategoryId));
        _scenario.UnitOfWork.Transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
        _scenario.UnitOfWork.CreditCardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
        Assert.Equal(3, _budget.Used);

        // Assert: o modelo sabe que nada mudou ainda
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Equal("aguardando_confirmacao", content.GetProperty("situacao").GetString());
        Assert.Equal(3, content.GetProperty("transacoesPropostas").GetInt32());
        Assert.Equal("Casa", content.GetProperty("itens")[2].GetProperty("novaCategoria").GetString());
        Assert.False(content.TryGetProperty("aviso", out _));
        Assert.Equal("proposta de recategorização em lote (3 itens, 0 recusados)", result.Summary);
    }

    [Fact]
    public async Task ExecuteAsync_WithInvalidItems_ShouldLeaveThemOutWithReasonAndKeepTheOthers()
    {
        // Arrange: uma válida, uma inexistente, uma receita para categoria de despesa e uma que já está na categoria
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var account = _scenario.AddAccount(UserId);
        var valid = _scenario.AddTransaction(UserId, account, null);
        var income = _scenario.AddTransaction(UserId, account, null, TransactionType.Income, description: "SALARIO");
        var alreadyThere = _scenario.AddTransaction(UserId, account, transport.Id, description: "99 POP");
        var unknownId = NewId();

        // Act
        var result = await RunAsync([Group(transport, valid.Id, unknownId, income.Id, alreadyThere.Id)]);

        // Assert: o lote fica só com a válida
        Assert.False(result.IsError);
        var item = Assert.Single(Assert.Single(_scenario.Actions).Items);
        Assert.Equal(valid.Id, item.Payload.TransactionId);
        Assert.Equal(1, _budget.Used);

        // Assert: cada recusa volta ao modelo com o motivo
        var rejected = AssistantToolScenario.ParseContent(result).GetProperty("recusadas");
        Assert.Equal(3, rejected.GetArrayLength());
        Assert.Equal(unknownId, rejected[0].GetProperty("transacao").GetString());
        Assert.Equal("A transação não foi encontrada.", rejected[0].GetProperty("motivo").GetString());
        Assert.Equal("SALARIO", rejected[1].GetProperty("transacao").GetString());
        Assert.Contains("receita", rejected[1].GetProperty("motivo").GetString());
        Assert.Equal("Já está na categoria \"Transporte\".", rejected[2].GetProperty("motivo").GetString());
        Assert.Equal("proposta de recategorização em lote (1 itens, 3 recusados)", result.Summary);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnknownCategory_ShouldRejectTheWholeGroupOnly()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var otherUsers = _scenario.AddCategory(OtherUserId, "Alheia");
        var account = _scenario.AddAccount(UserId);
        var first = _scenario.AddTransaction(UserId, account, null);
        var second = _scenario.AddTransaction(UserId, account, null, description: "METRO SP");

        // Act
        var result = await RunAsync([Group(otherUsers, first.Id), Group(transport, second.Id)]);

        // Assert
        Assert.False(result.IsError);
        Assert.Equal(second.Id, Assert.Single(Assert.Single(_scenario.Actions).Items).Payload.TransactionId);
        var rejected = AssistantToolScenario.ParseContent(result).GetProperty("recusadas");
        Assert.Equal("A categoria não foi encontrada.", Assert.Single(rejected.EnumerateArray()).GetProperty("motivo").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_WithNoValidItem_ShouldReturnNotAllowedWithReasonsAndCreateNothing()
    {
        // Arrange: transferência e compra que já está na categoria
        var home = _scenario.AddCategory(UserId, "Casa");
        var transfer = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null, TransactionType.Transfer);
        var alreadyHome = _scenario.AddCardPurchase(UserId, home.Id, installments: 2)[1];

        // Act
        var result = await RunAsync([Group(home, transfer.Id, alreadyHome.Id)]);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        Assert.Null(result.PendingAction);
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Contains("Nada foi proposto", content.GetProperty("erro").GetString());
        Assert.Equal(2, content.GetProperty("recusadas").GetArrayLength());
        Assert.Equal(0, _budget.Used);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithRepeatedTransaction_ShouldIncludeItOnceWithFirstCategory()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var uber = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);

        // Act
        var result = await RunAsync([Group(transport, uber.Id, uber.Id), Group(work, uber.Id)]);

        // Assert
        Assert.False(result.IsError);
        var item = Assert.Single(Assert.Single(_scenario.Actions).Items);
        Assert.Equal("Transporte", item.Payload.ToCategoryName);
        Assert.Equal(1, _budget.Used);
    }

    [Fact]
    public async Task ExecuteAsync_WithSeveralInstallmentsOfTheSamePurchase_ShouldKeepOneItemPerPurchase()
    {
        // Arrange: três parcelas do notebook (como a busca devolve, uma linha por parcela) e um Uber
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var notebook = _scenario.AddCardPurchase(UserId, null, installments: 3, description: "Notebook Dell");
        var uber = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null, description: "UBER *TRIP");

        // Act
        var result = await RunAsync([Group(work, notebook[2].Id, notebook[1].Id, uber.Id, notebook[0].Id)]);

        // Assert: a primeira parcela pedida representa a compra; as outras saem sem recusa
        Assert.False(result.IsError);
        var action = Assert.Single(_scenario.Actions);
        Assert.Equal([notebook[2].Id, uber.Id], action.Items.Select(item => item.Payload.TransactionId));
        Assert.Equal(3, action.Items[0].Payload.Installments);
        Assert.Equal(2, _budget.Used);

        // Assert: o modelo sabe que as parcelas repetidas foram descartadas
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Equal(2, content.GetProperty("parcelasDaMesmaCompra").GetInt32());
        Assert.Contains("vale para todas as parcelas", content.GetProperty("parcelas").GetString());
        Assert.False(content.TryGetProperty("recusadas", out _));
        Assert.Contains("2 parcelas repetidas", result.Summary);
    }

    [Fact]
    public async Task ExecuteAsync_WithRepeatedInstallmentsAboveTheLimit_ShouldNotCountThemAsLeftOut()
    {
        // Arrange: resta 1 vaga; a compra vem em duas parcelas e há outra transação depois
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var notebook = _scenario.AddCardPurchase(UserId, null, installments: 2, description: "Notebook Dell");
        var uber = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null, description: "UBER *TRIP");
        _budget.TryReserve(_budget.Limit - 1);

        // Act
        var result = await RunAsync([Group(work, notebook[0].Id, notebook[1].Id, uber.Id)]);

        // Assert: a compra entra; a parcela repetida não conta como fora do limite, o Uber sim
        Assert.Equal([notebook[0].Id], Assert.Single(_scenario.Actions).Items.Select(item => item.Payload.TransactionId));
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Equal(1, content.GetProperty("parcelasDaMesmaCompra").GetInt32());
        Assert.Equal(1, content.GetProperty("naoIncluidasPeloLimite").GetInt32());
    }

    [Fact]
    public async Task ExecuteAsync_WithOnlyInstallmentsOfAPurchaseAlreadyInTheCategory_ShouldRefuseOnce()
    {
        // Arrange: duas parcelas de uma compra que já está em Trabalho
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var notebook = _scenario.AddCardPurchase(UserId, work.Id, installments: 2, description: "Notebook Dell");

        // Act
        var result = await RunAsync([Group(work, notebook[0].Id, notebook[1].Id)]);

        // Assert: uma recusa só (a da compra) e a parcela repetida apenas contada
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Single(content.GetProperty("recusadas").EnumerateArray());
        Assert.Equal(1, content.GetProperty("parcelasDaMesmaCompra").GetInt32());
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_AboveTheLimit_ShouldProposeOnlyWhatFitsAndReportTheRest()
    {
        // Arrange: restam 2 vagas para 5 transações
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var account = _scenario.AddAccount(UserId);
        var ids = Enumerable.Range(0, 5).Select(i => _scenario.AddTransaction(UserId, account, null, description: $"CORRIDA {i}").Id).ToArray();
        _budget.TryReserve(_budget.Limit - 2);

        // Act
        var result = await RunAsync([Group(transport, ids)]);

        // Assert: entram as duas primeiras
        Assert.False(result.IsError);
        Assert.Equal(ids.Take(2), Assert.Single(_scenario.Actions).Items.Select(item => item.Payload.TransactionId));
        Assert.Equal(0, _budget.Remaining);

        // Assert: o modelo recebe quantas ficaram de fora e o pedido de aviso
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Equal(3, content.GetProperty("naoIncluidasPeloLimite").GetInt32());
        Assert.Contains("Avise o usuário", content.GetProperty("aviso").GetString());
        Assert.Contains($"limite de {AssistantProposalBudget.DefaultLimit}", content.GetProperty("aviso").GetString());
        Assert.EndsWith("3 fora do limite)", result.Summary);
    }

    [Fact]
    public async Task ExecuteAsync_WhenLimitIsAlreadyReached_ShouldReturnNotAllowed()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var uber = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);
        _budget.TryReserve(_budget.Limit);

        // Act
        var result = await RunAsync([Group(transport, uber.Id)]);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        Assert.Contains($"Limite de {AssistantProposalBudget.DefaultLimit} transações", AssistantToolScenario.ParseContent(result).GetProperty("erro").GetString());
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WhenSavingFails_ShouldReturnTheReservedSlots()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var account = _scenario.AddAccount(UserId);
        var first = _scenario.AddTransaction(UserId, account, null);
        var second = _scenario.AddTransaction(UserId, account, null, description: "METRO SP");
        _scenario.UnitOfWork.AssistantPendingActions.AddAsync(Arg.Any<AssistantPendingAction>())
            .Returns<Task<AssistantPendingAction>>(_ => throw new InvalidOperationException("falha no banco"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync([Group(transport, first.Id, second.Id)]));
        Assert.Equal(0, _budget.Used);
    }

    [Fact]
    public async Task ExecuteAsync_OutsideAgentLoop_ShouldRefuseWithoutCreatingAction()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var uber = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);

        // Act
        var withoutLoop = await RunAsync([Group(transport, uber.Id)], new ToolContext(UserId));
        var withoutBudget = await RunAsync(
            [Group(transport, uber.Id)],
            new ToolContext(UserId) { ConversationId = ConversationId, MessageId = MessageId });

        // Assert
        Assert.Equal(AssistantToolErrorCodes.ToolFailed, withoutLoop.ErrorCode);
        Assert.Equal(AssistantToolErrorCodes.ToolFailed, withoutBudget.ErrorCode);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"grupos\":[]}")]
    [InlineData("{\"grupos\":[null]}")]
    [InlineData("{\"grupos\":[{\"novaCategoriaId\":\"64b7f0c2a1b2c3d4e5f60718\",\"transacaoIds\":[]}]}")]
    [InlineData("{\"grupos\":[{\"novaCategoriaId\":\"abc\",\"transacaoIds\":[\"64b7f0c2a1b2c3d4e5f60718\"]}]}")]
    [InlineData("{\"grupos\":[{\"novaCategoriaId\":\"64b7f0c2a1b2c3d4e5f60718\",\"transacaoIds\":[\"abc\"]}]}")]
    [InlineData("{\"grupos\":[{\"transacaoIds\":[\"64b7f0c2a1b2c3d4e5f60718\"]}]}")]
    public async Task ExecuteAsync_WithMissingOrMalformedArguments_ShouldReturnInvalidArguments(string json)
    {
        // Act
        var result = await RunJsonAsync(AssistantToolScenario.Args(json));

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithMoreThanFiftyTransactions_ShouldReturnInvalidArguments()
    {
        // Arrange
        var ids = Enumerable.Range(0, AssistantToolLimits.MaxItems + 1).Select(_ => NewId()).ToArray();

        // Act
        var result = await RunAsync([new { novaCategoriaId = NewId(), transacaoIds = ids }]);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public void Descriptions_ShouldPointEachWriteToolToTheOther()
    {
        // Arrange
        var single = new ProposeRecategorizationTool(_scenario.UnitOfWork, Time, new ProposeRecategorizationToolValidator());
        var batch = new ProposeRecategorizationsTool(_scenario.UnitOfWork, Time, new ProposeRecategorizationsToolValidator());

        // Assert: uma transação na individual, duas ou mais no lote, e o aviso do limite nas duas
        Assert.Contains("use propor_recategorizacoes", single.Description);
        Assert.Contains("use propor_recategorizacao)", batch.Description);
        Assert.Contains("Parcelas da mesma compra", batch.Description);
        Assert.Contains("conta como uma transação só", single.Description);
        Assert.Contains("duas ou mais", batch.Description);
        Assert.Contains("Não busque todas as transações antes de propor", batch.Description);
        Assert.Contains($"até {AssistantProposalBudget.DefaultLimit} por resposta", batch.Description);
        Assert.Contains("limite", single.Description);
        Assert.Contains("limite", batch.Description);
        Assert.Equal(AssistantProposalBudget.DefaultLimit, batch.InputSchema
            .GetProperty("properties").GetProperty("grupos").GetProperty("items")
            .GetProperty("properties").GetProperty("transacaoIds").GetProperty("maxItems").GetInt32());
    }
}
