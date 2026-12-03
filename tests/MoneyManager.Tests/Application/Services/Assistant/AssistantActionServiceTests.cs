using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantRecategorizationScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantActionServiceTests
{
    private readonly AssistantRecategorizationScenario _scenario = new();
    private readonly ISubscriptionService _subscriptions = Substitute.For<ISubscriptionService>();
    private readonly ITransactionService _transactions = Substitute.For<ITransactionService>();
    private readonly ICreditCardTransactionService _cardTransactions = Substitute.For<ICreditCardTransactionService>();

    private AssistantActionService CreateService() => new(
        _scenario.UnitOfWork,
        _subscriptions,
        _transactions,
        _cardTransactions,
        Time,
        NullLogger<AssistantActionService>.Instance);

    /// <summary>Transação de conta do usuário em Transporte e proposta pendente para Trabalho.</summary>
    private (Transaction Transaction, Category Work, AssistantPendingAction Action) ArrangeAccountProposal(
        AssistantPendingActionStatus status = AssistantPendingActionStatus.Pending,
        DateTime? expiresAt = null)
    {
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var work = _scenario.AddCategory(UserId, "Trabalho");
        var transaction = _scenario.AddTransaction(UserId, _scenario.AddAccount(UserId), transport.Id);
        var action = _scenario.AddAction(UserId, transaction.Id, AssistantTransactionSource.Account, transport.Id, work, status, expiresAt);
        return (transaction, work, action);
    }

    // --- Confirmar ---

    [Fact]
    public async Task ConfirmAsync_WithAccountTransaction_ShouldUpdateCategoryThroughManualEditPath()
    {
        // Arrange
        var (transaction, work, action) = ArrangeAccountProposal();

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert: mesmo caminho da edição manual, mudando só a categoria
        await _transactions.Received(1).UpdateAsync(UserId, transaction.Id, Arg.Is<CreateTransactionRequestDto>(request =>
            request.CategoryId == work.Id
            && request.AccountId == transaction.AccountId
            && request.Type == transaction.Type
            && request.Amount == transaction.Amount
            && request.Date == transaction.Date
            && request.Description == transaction.Description
            && request.Tags.SequenceEqual(transaction.Tags)
            && request.Notes == transaction.Notes
            && request.Status == transaction.Status
            && request.Source == transaction.Source
            && request.ExternalId == transaction.ExternalId
            && request.OpenBankingCategoryId == transaction.OpenBankingCategoryId));
        await _cardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);

        Assert.Equal("Confirmed", result.Status);
        Assert.Equal(_scenario.Now, result.ResolvedAt);
        Assert.Equal("Trabalho", result.ToCategoryName);
        var stored = _scenario.Actions.Single();
        Assert.Equal(AssistantPendingActionStatus.Confirmed, stored.Status);
        Assert.Equal(_scenario.Now, stored.ResolvedAt);
        await _subscriptions.Received(1).EnsurePremiumAccessAsync(UserId);
    }

    [Fact]
    public async Task ConfirmAsync_WithInstallmentPurchase_ShouldUpdateWholePurchaseThroughCardService()
    {
        // Arrange
        var shopping = _scenario.AddCategory(UserId, "Compras");
        var home = _scenario.AddCategory(UserId, "Casa");
        var installments = _scenario.AddCardPurchase(UserId, shopping.Id, installments: 3, totalAmount: 900m);
        var action = _scenario.AddAction(UserId, installments[1].Id, AssistantTransactionSource.Card, shopping.Id, home);

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert: só a categoria, pelo serviço de cartão (todas as parcelas); a edição completa da tela,
        // que regrava valor, data e descrição, não é usada
        await _cardTransactions.Received(1).UpdateCategoryAsync(UserId, installments[1].Id, home.Id);
        await _cardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        Assert.Equal("Confirmed", result.Status);
    }

    [Fact]
    public async Task ConfirmAsync_Twice_ShouldReturnSameResultWithoutWritingAgain()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal();
        var service = CreateService();

        // Act
        var first = await service.ConfirmAsync(UserId, action.Id);
        var second = await service.ConfirmAsync(UserId, action.Id);

        // Assert
        await _transactions.ReceivedWithAnyArgs(1).UpdateAsync(default!, default!, default!);
        Assert.Equal(first.Status, second.Status);
        Assert.Equal(first.ResolvedAt, second.ResolvedAt);
        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task ConfirmAsync_WhenAnotherRequestConfirmedFirst_ShouldReturnConfirmedWithoutWriting()
    {
        // Arrange: a proposta é confirmada por outra requisição entre a leitura e a reserva
        var (_, _, action) = ArrangeAccountProposal();
        _scenario.UnitOfWork.AssistantPendingActions
            .TryChangeStatusAsync(action.Id, UserId, AssistantPendingActionStatus.Pending, AssistantPendingActionStatus.Confirmed,
                Arg.Any<DateTime?>(), Arg.Any<DateTime>(), Arg.Any<DateTime?>())
            .Returns(_ =>
            {
                action.Status = AssistantPendingActionStatus.Confirmed;
                action.ResolvedAt = _scenario.Now;
                return false;
            });

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    [Fact]
    public async Task ConfirmAsync_WithActionOfOtherUserOrUnknown_ShouldThrowNotFound()
    {
        // Arrange
        var transport = _scenario.AddCategory(OtherUserId, "Transporte");
        var work = _scenario.AddCategory(OtherUserId, "Trabalho");
        var transaction = _scenario.AddTransaction(OtherUserId, _scenario.AddAccount(OtherUserId), transport.Id);
        var foreign = _scenario.AddAction(OtherUserId, transaction.Id, AssistantTransactionSource.Account, transport.Id, work);
        var service = CreateService();

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ConfirmAsync(UserId, foreign.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ConfirmAsync(UserId, NewId()));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ConfirmAsync(UserId, "nao-e-id"));
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        Assert.Equal(AssistantPendingActionStatus.Pending, foreign.Status);
    }

    [Fact]
    public async Task ConfirmAsync_WhenExpired_ShouldThrowConflictWithoutWriting()
    {
        // Arrange: venceu há um minuto (o TTL ainda não apagou)
        var (transaction, _, action) = ArrangeAccountProposal(expiresAt: _scenario.Now.AddMinutes(-1));

        // Act
        var error = await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));

        // Assert
        Assert.Equal(AssistantActionService.ExpiredMessage, error.Message);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        Assert.Equal(AssistantPendingActionStatus.Pending, action.Status);
        Assert.NotNull(transaction.CategoryId);
    }

    [Fact]
    public async Task ConfirmAsync_WhenCancelled_ShouldThrowConflictWithoutWriting()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal(AssistantPendingActionStatus.Cancelled);

        // Act
        var error = await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));

        // Assert
        Assert.Equal(AssistantActionService.CancelledMessage, error.Message);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    [Fact]
    public async Task ConfirmAsync_WhenCategoryChangedAfterProposal_ShouldNotOverwrite()
    {
        // Arrange: o usuário mudou a categoria na tela depois da proposta
        var (transaction, _, action) = ArrangeAccountProposal();
        var leisure = _scenario.AddCategory(UserId, "Lazer");
        transaction.CategoryId = leisure.Id;

        // Act
        var error = await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));

        // Assert
        Assert.Equal(AssistantActionService.CategoryChangedMessage, error.Message);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        Assert.Equal(AssistantPendingActionStatus.Pending, action.Status);
    }

    [Fact]
    public async Task ConfirmAsync_WhenTransactionOrTargetCategoryWasDeleted_ShouldThrowConflict()
    {
        // Arrange
        var (transaction, work, action) = ArrangeAccountProposal();
        var service = CreateService();

        // Act & Assert: categoria de destino excluída
        work.IsDeleted = true;
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => service.ConfirmAsync(UserId, action.Id));

        // Act & Assert: transação excluída
        work.IsDeleted = false;
        transaction.IsDeleted = true;
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => service.ConfirmAsync(UserId, action.Id));

        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    [Fact]
    public async Task ConfirmAsync_WithInvoiceClosedOrPaid_ShouldStillChangeOnlyTheCategory()
    {
        // Arrange: especificação 010 — fatura fechada ou paga não bloqueia a troca de categoria
        var shopping = _scenario.AddCategory(UserId, "Compras");
        var home = _scenario.AddCategory(UserId, "Casa");
        var installments = _scenario.AddCardPurchase(UserId, shopping.Id, installments: 2);
        var action = _scenario.AddAction(UserId, installments[0].Id, AssistantTransactionSource.Card, shopping.Id, home);
        _scenario.Invoices.Single(i => i.Id == installments[0].InvoiceId).Status = InvoiceStatus.Closed;
        _scenario.Invoices.Single(i => i.Id == installments[1].InvoiceId).Status = InvoiceStatus.Paid;

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        await _cardTransactions.Received(1).UpdateCategoryAsync(UserId, installments[0].Id, home.Id);
        await _cardTransactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    [Fact]
    public async Task ConfirmAsync_WhenWriteFails_ShouldReturnActionToPendingAndRethrow()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal();
        _transactions.UpdateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CreateTransactionRequestDto>())
            .ThrowsAsync(new ConcurrencyException());

        // Act
        await Assert.ThrowsAsync<ConcurrencyException>(() => CreateService().ConfirmAsync(UserId, action.Id));

        // Assert: o usuário pode tentar de novo
        Assert.Equal(AssistantPendingActionStatus.Pending, action.Status);
        Assert.Null(action.ResolvedAt);
    }

    [Fact]
    public async Task ConfirmAsync_WithoutPremium_ShouldThrowBeforeReadingAction()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal();
        _subscriptions.EnsurePremiumAccessAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => CreateService().ConfirmAsync(UserId, action.Id));
        await _scenario.UnitOfWork.AssistantPendingActions.DidNotReceiveWithAnyArgs().GetByIdAsync(default!);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    // --- Cancelar ---

    [Fact]
    public async Task CancelAsync_WithPendingAction_ShouldCancelWithoutWriting()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal();

        // Act
        var result = await CreateService().CancelAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Cancelled", result.Status);
        Assert.Equal(AssistantPendingActionStatus.Cancelled, action.Status);
        Assert.Equal(_scenario.Now, action.ResolvedAt);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);

        // Act & Assert: cancelada não pode mais ser confirmada
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));
    }

    [Fact]
    public async Task CancelAsync_Twice_ShouldReturnCancelled()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal();
        var service = CreateService();
        var first = await service.CancelAsync(UserId, action.Id);

        // Act
        var second = await service.CancelAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Cancelled", second.Status);
        Assert.Equal(first.ResolvedAt, second.ResolvedAt);
    }

    [Fact]
    public async Task CancelAsync_WhenAlreadyConfirmed_ShouldThrowConflict()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal(AssistantPendingActionStatus.Confirmed);

        // Act
        var error = await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().CancelAsync(UserId, action.Id));

        // Assert
        Assert.Equal(AssistantActionService.AlreadyConfirmedMessage, error.Message);
        Assert.Equal(AssistantPendingActionStatus.Confirmed, action.Status);
    }

    [Fact]
    public async Task CancelAsync_WhenExpired_ShouldReturnExpiredWithoutChanging()
    {
        // Arrange
        var (_, _, action) = ArrangeAccountProposal(expiresAt: _scenario.Now.AddSeconds(-1));

        // Act
        var result = await CreateService().CancelAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Expired", result.Status);
        Assert.Equal(AssistantPendingActionStatus.Pending, action.Status);
    }

    [Fact]
    public async Task CancelAsync_WithActionOfOtherUser_ShouldThrowNotFound()
    {
        // Arrange
        var work = _scenario.AddCategory(OtherUserId, "Trabalho");
        var foreign = _scenario.AddAction(OtherUserId, NewId(), AssistantTransactionSource.Account, null, work);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().CancelAsync(UserId, foreign.Id));
        Assert.Equal(AssistantPendingActionStatus.Pending, foreign.Status);
    }

    // --- Cartão de confirmação ---

    [Fact]
    public void Map_FromProposalWithoutStoredAction_ShouldShowExpired()
    {
        // Arrange: a proposta venceu pendente e o índice TTL a apagou
        var proposal = new AssistantActionProposal
        {
            ActionId = NewId(),
            Payload = new AssistantRecategorizationPayload { Description = "UBER *TRIP", FromCategoryName = "Transporte", ToCategoryName = "Trabalho" },
            ExpiresAt = Time.GetUtcNow().UtcDateTime.AddMinutes(-20)
        };

        // Act
        AssistantPendingActionResponseDto card = AssistantActionService.Map(proposal, "message-1", null, Time.GetUtcNow().UtcDateTime);

        // Assert
        Assert.Equal("Expired", card.Status);
        Assert.Equal(proposal.ActionId, card.Id);
        Assert.Equal("message-1", card.MessageId);
        Assert.Equal("Transporte", card.FromCategoryName);
        Assert.Equal("Trabalho", card.ToCategoryName);
    }

    // --- Lote (especificação 010) ---

    /// <summary>
    /// Lote pendente para Transporte com duas transações de conta e uma compra de cartão de 3
    /// parcelas, todas sem categoria.
    /// </summary>
    private (Transaction First, Transaction Second, CreditCardTransaction Purchase, Category Transport, AssistantPendingAction Action) ArrangeBatch(
        AssistantPendingActionStatus status = AssistantPendingActionStatus.Pending,
        DateTime? expiresAt = null)
    {
        var transport = _scenario.AddCategory(UserId, "Transporte");
        var account = _scenario.AddAccount(UserId);
        var first = _scenario.AddTransaction(UserId, account, null);
        var second = _scenario.AddTransaction(UserId, account, null, description: "METRO SP");
        var purchase = _scenario.AddCardPurchase(UserId, null, installments: 3)[0];
        var action = _scenario.AddBatchAction(
            UserId,
            transport,
            [
                (first.Id, AssistantTransactionSource.Account, null),
                (second.Id, AssistantTransactionSource.Account, null),
                (purchase.Id, AssistantTransactionSource.Card, null)
            ],
            status,
            expiresAt);
        return (first, second, purchase, transport, action);
    }

    private AssistantPendingAction StoredAction(string id) => _scenario.Actions.Single(action => action.Id == id);

    [Fact]
    public async Task ConfirmAsync_BatchWithoutSelection_ShouldApplyEveryItemThroughManualEditPath()
    {
        // Arrange
        var (first, second, purchase, transport, action) = ArrangeBatch();

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert: cada item pelo serviço da edição manual
        await _transactions.Received(1).UpdateAsync(UserId, first.Id, Arg.Is<CreateTransactionRequestDto>(r => r.CategoryId == transport.Id));
        await _transactions.Received(1).UpdateAsync(UserId, second.Id, Arg.Is<CreateTransactionRequestDto>(r => r.CategoryId == transport.Id));
        await _cardTransactions.Received(1).UpdateCategoryAsync(UserId, purchase.Id, transport.Id);

        // Assert: lote confirmado e todos os itens aplicados, também no banco
        Assert.Equal("Confirmed", result.Status);
        Assert.Equal("RecategorizeBatch", result.Type);
        Assert.All(result.Items, item => Assert.Equal("Applied", item.Status));
        Assert.Equal(AssistantPendingActionStatus.Confirmed, StoredAction(action.Id).Status);
        Assert.All(StoredAction(action.Id).Items, item => Assert.Equal(AssistantRecategorizationItemStatus.Applied, item.Status));
    }

    [Fact]
    public async Task ConfirmAsync_BatchWithSelection_ShouldApplyOnlySelectedAndSaveAfterEachItem()
    {
        // Arrange
        var (first, second, purchase, _, action) = ArrangeBatch();

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id, [first.Id, purchase.Id]);

        // Assert: o não selecionado não é gravado
        await _transactions.Received(1).UpdateAsync(UserId, first.Id, Arg.Any<CreateTransactionRequestDto>());
        await _transactions.DidNotReceive().UpdateAsync(UserId, second.Id, Arg.Any<CreateTransactionRequestDto>());
        await _cardTransactions.Received(1).UpdateCategoryAsync(UserId, purchase.Id, Arg.Any<string>());
        Assert.Equal(["Applied", "NotSelected", "Applied"], result.Items.Select(item => item.Status));

        // Assert: a situação foi gravada depois de cada item processado
        Assert.Equal(
        [
            [AssistantRecategorizationItemStatus.Applied, AssistantRecategorizationItemStatus.NotSelected, AssistantRecategorizationItemStatus.Pending],
            [AssistantRecategorizationItemStatus.Applied, AssistantRecategorizationItemStatus.NotSelected, AssistantRecategorizationItemStatus.Applied]
        ], _scenario.ItemUpdates);
    }

    [Fact]
    public async Task ConfirmAsync_BatchWithIdOutsideBatch_ShouldThrowWithoutReservingOrWriting()
    {
        // Arrange
        var (first, _, _, _, action) = ArrangeBatch();

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService().ConfirmAsync(UserId, action.Id, [first.Id, NewId()]));

        // Assert
        Assert.Equal(AssistantActionService.ItemNotInBatchMessage, error.Message);
        Assert.Equal(AssistantPendingActionStatus.Pending, StoredAction(action.Id).Status);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        Assert.Empty(_scenario.ItemUpdates);
    }

    [Fact]
    public async Task ConfirmAsync_BatchWithItemsThatChanged_ShouldFailOnlyThoseAndApplyTheOthers()
    {
        // Arrange: a primeira ganhou categoria e a segunda foi excluída; a compra com parcela em fatura
        // paga continua podendo mudar de categoria (especificação 010)
        var (first, second, purchase, _, action) = ArrangeBatch();
        first.CategoryId = _scenario.AddCategory(UserId, "Lazer").Id;
        second.IsDeleted = true;
        _scenario.Invoices.Single(invoice => invoice.Id == purchase.InvoiceId).Status = InvoiceStatus.Paid;
        var valid = _scenario.AddTransaction(UserId, _scenario.Accounts[0], null, description: "99 POP");
        StoredAction(action.Id).Items.Add(new AssistantRecategorizationItem
        {
            Payload = new AssistantRecategorizationPayload
            {
                Source = AssistantTransactionSource.Account,
                TransactionId = valid.Id,
                ToCategoryId = action.Items[0].Payload.ToCategoryId,
                ToCategoryName = "Transporte"
            }
        });

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert: só a válida foi gravada; as outras ficam com o motivo
        Assert.Equal("Confirmed", result.Status);
        Assert.Equal(["Failed", "Failed", "Applied", "Applied"], result.Items.Select(item => item.Status));
        Assert.Equal(AssistantActionService.ItemCategoryChangedMessage, result.Items[0].FailureMessage);
        Assert.Equal(AssistantRecategorization.TransactionNotFoundMessage, result.Items[1].FailureMessage);
        Assert.Null(result.Items[2].FailureMessage);
        Assert.Null(result.Items[3].FailureMessage);
        await _transactions.Received(1).UpdateAsync(UserId, valid.Id, Arg.Any<CreateTransactionRequestDto>());
        await _transactions.DidNotReceive().UpdateAsync(UserId, first.Id, Arg.Any<CreateTransactionRequestDto>());
        await _cardTransactions.Received(1).UpdateCategoryAsync(UserId, purchase.Id, Arg.Any<string>());
    }

    [Fact]
    public async Task ConfirmAsync_BatchWhenTargetCategoryWasDeleted_ShouldFailEveryItem()
    {
        // Arrange
        var (_, _, _, transport, action) = ArrangeBatch();
        transport.IsDeleted = true;

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        Assert.All(result.Items, item =>
        {
            Assert.Equal("Failed", item.Status);
            Assert.Equal("A categoria \"Transporte\" não existe mais.", item.FailureMessage);
        });
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    [Fact]
    public async Task ConfirmAsync_BatchWhenOneWriteThrows_ShouldFailThatItemAndKeepGoingWithoutReturningToPending()
    {
        // Arrange
        var (first, second, _, _, action) = ArrangeBatch();
        _transactions.UpdateAsync(UserId, first.Id, Arg.Any<CreateTransactionRequestDto>())
            .ThrowsAsync(new ConcurrencyException("conflito"));

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        Assert.Equal(["Failed", "Applied", "Applied"], result.Items.Select(item => item.Status));
        Assert.Equal(AssistantActionService.ItemFailedMessage, result.Items[0].FailureMessage);
        await _transactions.Received(1).UpdateAsync(UserId, second.Id, Arg.Any<CreateTransactionRequestDto>());
        Assert.Equal(AssistantPendingActionStatus.Confirmed, StoredAction(action.Id).Status);
        Assert.Equal(AssistantRecategorizationItemStatus.Failed, StoredAction(action.Id).Items[0].Status);
    }

    [Fact]
    public async Task ConfirmAsync_BatchTwice_ShouldReturnSameResultWithoutWritingAgain()
    {
        // Arrange
        var (first, _, _, _, action) = ArrangeBatch();
        var service = CreateService();
        var firstResult = await service.ConfirmAsync(UserId, action.Id, [first.Id]);
        _transactions.ClearReceivedCalls();
        _cardTransactions.ClearReceivedCalls();

        // Act: mesmo com outra seleção, nada é gravado de novo
        var secondResult = await service.ConfirmAsync(UserId, action.Id);

        // Assert
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        await _cardTransactions.DidNotReceiveWithAnyArgs().UpdateCategoryAsync(default!, default!, default!);
        Assert.Equal(firstResult.Items.Select(item => item.Status), secondResult.Items.Select(item => item.Status));
        Assert.Equal(["Applied", "NotSelected", "NotSelected"], secondResult.Items.Select(item => item.Status));
    }

    [Fact]
    public async Task ConfirmAsync_BatchWhenAnotherRequestConfirmedFirst_ShouldNotWrite()
    {
        // Arrange: a reserva atômica falha porque outra confirmação chegou antes
        var (_, _, _, _, action) = ArrangeBatch();
        _scenario.UnitOfWork.AssistantPendingActions
            .TryChangeStatusAsync(action.Id, UserId, AssistantPendingActionStatus.Pending, AssistantPendingActionStatus.Confirmed,
                Arg.Any<DateTime?>(), Arg.Any<DateTime>(), Arg.Any<DateTime?>())
            .Returns(_ =>
            {
                StoredAction(action.Id).Status = AssistantPendingActionStatus.Confirmed;
                return false;
            });

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        await _cardTransactions.DidNotReceiveWithAnyArgs().UpdateCategoryAsync(default!, default!, default!);
        Assert.Empty(_scenario.ItemUpdates);
    }

    [Theory]
    [InlineData(AssistantPendingActionStatus.Cancelled, 5)]
    [InlineData(AssistantPendingActionStatus.Pending, -1)]
    public async Task ConfirmAsync_BatchCancelledOrExpired_ShouldThrowConflictWithoutWriting(AssistantPendingActionStatus status, int minutesToExpire)
    {
        // Arrange
        var (_, _, _, _, action) = ArrangeBatch(status, _scenario.Now.AddMinutes(minutesToExpire));

        // Act & Assert
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        Assert.Empty(_scenario.ItemUpdates);
    }

    [Fact]
    public async Task ConfirmAsync_BatchOfOtherUser_ShouldThrowNotFound()
    {
        // Arrange
        var (_, _, _, _, action) = ArrangeBatch();

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().ConfirmAsync(OtherUserId, action.Id));
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
    }

    [Fact]
    public async Task CancelAsync_Batch_ShouldCancelLikeSingleProposal()
    {
        // Arrange
        var (_, _, _, _, action) = ArrangeBatch();

        // Act
        var result = await CreateService().CancelAsync(UserId, action.Id);

        // Assert
        Assert.Equal("Cancelled", result.Status);
        Assert.All(result.Items, item => Assert.Equal("Pending", item.Status));
        await _transactions.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default!, default!);
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));
    }

    [Fact]
    public async Task ConfirmAsync_SingleProposalWithSelection_ShouldIgnoreSelection()
    {
        // Arrange
        var (transaction, work, action) = ArrangeAccountProposal();

        // Act
        var result = await CreateService().ConfirmAsync(UserId, action.Id, [NewId()]);

        // Assert
        Assert.Equal("Confirmed", result.Status);
        Assert.Empty(result.Items);
        await _transactions.Received(1).UpdateAsync(UserId, transaction.Id, Arg.Is<CreateTransactionRequestDto>(r => r.CategoryId == work.Id));
    }
}
