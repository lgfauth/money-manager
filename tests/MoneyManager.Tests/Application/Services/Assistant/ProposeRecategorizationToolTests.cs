using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using NSubstitute;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantRecategorizationScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class ProposeRecategorizationToolTests
{
    private static readonly string ConversationId = NewId();
    private static readonly string MessageId = NewId();
    // Um teto por teste, como o loop cria um por pergunta
    private readonly AssistantProposalBudget _budget = new(AssistantProposalBudget.DefaultLimit);
    private readonly AssistantRecategorizationScenario _scenario = new();

    private ToolContext Context => new(UserId) { ConversationId = ConversationId, MessageId = MessageId, ProposalBudget = _budget };

    private Task<AssistantToolResult> RunAsync(string transactionId, string categoryId, ToolContext? context = null)
        => new ProposeRecategorizationTool(_scenario.UnitOfWork, Time, new ProposeRecategorizationToolValidator())
            .ExecuteAsync(
                context ?? Context,
                AssistantToolScenario.Args(new { transacaoId = transactionId, novaCategoriaId = categoryId }),
                CancellationToken.None);

    private void AssertNothingWritten()
    {
        Assert.Empty(_scenario.Actions);
        _scenario.UnitOfWork.Transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
        _scenario.UnitOfWork.CreditCardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task ExecuteAsync_WithAccountTransaction_ShouldCreatePendingActionWithoutChangingTransaction()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), transport.Id);

        // Act
        var result = await RunAsync(transaction.Id, work.Id);

        // Assert: a proposta foi gravada como pendente, ligada à resposta, com o antes e o depois
        Assert.False(result.IsError);
        var action = Assert.Single(_scenario.Actions);
        Assert.Same(action, result.PendingAction);
        Assert.Equal(UserId, action.UserId);
        Assert.Equal(ConversationId, action.ConversationId);
        Assert.Equal(MessageId, action.MessageId);
        Assert.Equal(AssistantPendingActionStatus.Pending, action.Status);
        Assert.Equal(AssistantPendingActionType.Recategorize, action.Type);
        Assert.Equal(_scenario.Now.AddMinutes(10), action.ExpiresAt);
        Assert.Equal(AssistantTransactionSource.Account, action.Payload.Source);
        Assert.Equal(transaction.Id, action.Payload.TransactionId);
        Assert.Equal(transport.Id, action.Payload.FromCategoryId);
        Assert.Equal("Transporte", action.Payload.FromCategoryName);
        Assert.Equal(work.Id, action.Payload.ToCategoryId);
        Assert.Equal("Trabalho", action.Payload.ToCategoryName);
        Assert.Equal(27.40m, action.Payload.Amount);
        Assert.Equal(1, action.Payload.Installments);

        // Assert: a transação não mudou e nada foi gravado nela
        Assert.Equal(transport.Id, transaction.CategoryId);
        _scenario.UnitOfWork.Transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);

        // Assert: o modelo sabe que nada foi alterado ainda
        var content = AssistantToolScenario.ParseContent(result);
        Assert.Equal("aguardando_confirmacao", content.GetProperty("situacao").GetString());
        Assert.Equal("Trabalho", content.GetProperty("novaCategoria").GetString());
        Assert.Equal(10, content.GetProperty("prazoMinutos").GetInt32());
        Assert.Null(result.Display);
    }

    [Fact]
    public async Task ExecuteAsync_WithInstallmentPurchase_ShouldProposeForWholePurchase()
    {
        // Arrange: qualquer parcela identifica a compra inteira
        var shopping = _scenario.AddCategory(UserId, "Compras");
        var home = _scenario.AddCategory(UserId, "Casa");
        var installments = _scenario.AddCardPurchase(UserId, shopping.Id, installments: 3, totalAmount: 900m);

        // Act
        var result = await RunAsync(installments[1].Id, home.Id);

        // Assert
        Assert.False(result.IsError);
        var payload = Assert.Single(_scenario.Actions).Payload;
        Assert.Equal(AssistantTransactionSource.Card, payload.Source);
        Assert.Equal(3, payload.Installments);
        Assert.Equal(900m, payload.Amount);
        Assert.Equal("Compras", payload.FromCategoryName);
        Assert.Equal(3, AssistantToolScenario.ParseContent(result).GetProperty("transacao").GetProperty("parcelas").GetInt32());
        Assert.All(installments, item => Assert.Equal(shopping.Id, item.CategoryId));
    }

    [Fact]
    public async Task ExecuteAsync_WithUncategorizedTransaction_ShouldShowSemCategoriaAsBefore()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), categoryId: null);

        // Act
        var result = await RunAsync(transaction.Id, work.Id);

        // Assert
        Assert.False(result.IsError);
        var payload = Assert.Single(_scenario.Actions).Payload;
        Assert.Null(payload.FromCategoryId);
        Assert.Equal("Sem categoria", payload.FromCategoryName);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnknownTransaction_ShouldReturnNotFoundToModel()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");

        // Act
        var result = await RunAsync(NewId(), work.Id);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotFound, result.ErrorCode);
        Assert.Contains("buscar_transacoes", result.ModelContent);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithTransactionOfOtherUser_ShouldReturnNotFoundWithoutLeakingData()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var foreignCategory = _scenario.AddCategory(OtherUserId, "Segredo");
        var foreign = _scenario.AddTransaction(OtherUserId, _scenario.AddAccount(OtherUserId), foreignCategory.Id, description: "Compra do outro");
        var foreignCard = _scenario.AddCardPurchase(OtherUserId, foreignCategory.Id);

        // Act
        var accountResult = await RunAsync(foreign.Id, work.Id);
        var cardResult = await RunAsync(foreignCard[0].Id, work.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotFound, accountResult.ErrorCode);
        Assert.Equal(AssistantToolErrorCodes.NotFound, cardResult.ErrorCode);
        Assert.DoesNotContain("Compra do outro", accountResult.ModelContent);
        Assert.DoesNotContain("Segredo", accountResult.ModelContent);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithDeletedTransaction_ShouldReturnNotFound()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);
        transaction.IsDeleted = true;

        // Act
        var result = await RunAsync(transaction.Id, work.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotFound, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithCategoryOfOtherUserOrDeleted_ShouldReturnNotFound()
    {
        // Arrange
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);
        var foreign = _scenario.AddCategory(OtherUserId, "Trabalho");
        var deleted = _scenario.AddCategory(UserId, "Antiga");
        deleted.IsDeleted = true;

        // Act
        var foreignResult = await RunAsync(transaction.Id, foreign.Id);
        var deletedResult = await RunAsync(transaction.Id, deleted.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotFound, foreignResult.ErrorCode);
        Assert.Contains("listar_categorias", foreignResult.ModelContent);
        Assert.Equal(AssistantToolErrorCodes.NotFound, deletedResult.ErrorCode);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData(TransactionType.Expense, CategoryType.Income)]
    [InlineData(TransactionType.Income, CategoryType.Expense)]
    public async Task ExecuteAsync_WithCategoryOfOtherType_ShouldRefuseAsIncompatible(TransactionType transactionType, CategoryType categoryType)
    {
        // Arrange
        var target = _scenario.AddCategory(UserId, "Destino", categoryType);
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null, transactionType);

        // Act
        var result = await RunAsync(transaction.Id, target.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithCardPurchaseAndIncomeCategory_ShouldRefuseAsIncompatible()
    {
        // Arrange
        var salary = _scenario.AddCategory(UserId, "Salário", CategoryType.Income);
        var purchase = _scenario.AddCardPurchase(UserId, null);

        // Act
        var result = await RunAsync(purchase[0].Id, salary.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        Assert.Contains("despesa", result.ModelContent);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithTransfer_ShouldRefuse()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transfer = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null, TransactionType.Transfer);

        // Act
        var result = await RunAsync(transfer.Id, work.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithSameCategory_ShouldRefuse()
    {
        // Arrange
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), transport.Id);

        // Act
        var result = await RunAsync(transaction.Id, transport.Id);

        // Assert
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithInstallmentInClosedOrPaidInvoice_ShouldStillPropose()
    {
        // Arrange: especificação 010 — a segunda parcela está numa fatura paga e a primeira numa
        // fechada; só a categoria muda na confirmação, então a proposta é criada
        var shopping = _scenario.AddCategory(UserId, "Compras");
        var home = _scenario.AddCategory(UserId, "Casa");
        var installments = _scenario.AddCardPurchase(UserId, shopping.Id, installments: 3);
        _scenario.Invoices.Single(i => i.Id == installments[0].InvoiceId).Status = InvoiceStatus.Closed;
        _scenario.Invoices.Single(i => i.Id == installments[1].InvoiceId).Status = InvoiceStatus.Paid;

        // Act
        var result = await RunAsync(installments[2].Id, home.Id);

        // Assert
        Assert.False(result.IsError);
        var action = Assert.Single(_scenario.Actions);
        Assert.Equal(3, action.Payload.Installments);
        Assert.Equal("Casa", action.Payload.ToCategoryName);
        _scenario.UnitOfWork.CreditCardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"transacaoId\":\"abc\",\"novaCategoriaId\":\"64b7f0c2a1b2c3d4e5f60718\"}")]
    [InlineData("{\"transacaoId\":\"64b7f0c2a1b2c3d4e5f60718\",\"novaCategoriaId\":\"\"}")]
    public async Task ExecuteAsync_WithMissingOrMalformedIds_ShouldReturnInvalidArguments(string json)
    {
        // Act
        var result = await new ProposeRecategorizationTool(_scenario.UnitOfWork, Time, new ProposeRecategorizationToolValidator())
            .ExecuteAsync(Context, AssistantToolScenario.Args(json), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_OutsideAgentLoop_ShouldRefuseWithoutCreatingAction()
    {
        // Arrange: sem a resposta em andamento não há cartão onde mostrar a proposta
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);

        // Act
        var result = await RunAsync(transaction.Id, work.Id, new ToolContext(UserId));

        // Assert
        Assert.True(result.IsError);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WithoutProposalBudget_ShouldRefuseWithoutCreatingAction()
    {
        // Arrange: o teto vem do loop; sem ele a proposta não tem limite e não é aceita
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);
        var context = new ToolContext(UserId) { ConversationId = ConversationId, MessageId = MessageId };

        // Act
        var result = await RunAsync(transaction.Id, work.Id, context);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.ToolFailed, result.ErrorCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WhenProposalIsCreated_ShouldConsumeOneSlotOfTheBudget()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);

        // Act
        var result = await RunAsync(transaction.Id, work.Id);

        // Assert
        Assert.False(result.IsError);
        Assert.Equal(1, _budget.Used);
    }

    [Fact]
    public async Task ExecuteAsync_WhenLimitIsReached_ShouldRefuseAndAskToWarnTheUser()
    {
        // Arrange: a resposta já propôs o máximo de transações
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);
        _budget.TryReserve(_budget.Limit);

        // Act
        var result = await RunAsync(transaction.Id, work.Id);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, result.ErrorCode);
        var error = AssistantToolScenario.ParseContent(result).GetProperty("erro").GetString();
        Assert.Contains($"Limite de {AssistantProposalBudget.DefaultLimit} transações", error);
        Assert.Contains("avise o usuário", error);
        Assert.Null(transaction.CategoryId);
        AssertNothingWritten();
    }

    [Fact]
    public async Task ExecuteAsync_WhenLastSlotIsTaken_ShouldProposeOnlyUpToTheLimit()
    {
        // Arrange: resta uma vaga para duas transações
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var account = _scenario.AddAccount(UserId);
        var first = _scenario.AddTransaction(UserId, account, null);
        var second = _scenario.AddTransaction(UserId, account, null);
        _budget.TryReserve(_budget.Limit - 1);

        // Act
        var accepted = await RunAsync(first.Id, work.Id);
        var refused = await RunAsync(second.Id, work.Id);

        // Assert
        Assert.False(accepted.IsError);
        Assert.True(refused.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotAllowed, refused.ErrorCode);
        Assert.Equal(first.Id, Assert.Single(_scenario.Actions).Payload.TransactionId);
    }

    [Fact]
    public async Task ExecuteAsync_WhenProposalIsRefused_ShouldNotConsumeTheBudget()
    {
        // Arrange: transferência não tem categoria
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transfer = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null, TransactionType.Transfer);

        // Act
        var result = await RunAsync(transfer.Id, work.Id);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(0, _budget.Used);
    }

    [Fact]
    public async Task ExecuteAsync_WhenSavingFails_ShouldReturnTheReservedSlot()
    {
        // Arrange
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), null);
        _scenario.UnitOfWork.AssistantPendingActions.AddAsync(Arg.Any<AssistantPendingAction>())
            .Returns<Task<AssistantPendingAction>>(_ => throw new InvalidOperationException("falha no banco"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(transaction.Id, work.Id));
        Assert.Equal(0, _budget.Used);
    }
}
