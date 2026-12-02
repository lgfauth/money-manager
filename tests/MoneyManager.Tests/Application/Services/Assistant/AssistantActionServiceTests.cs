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

        // Assert: o serviço de cartão muda todas as parcelas; valor, data e descrição ficam iguais
        var item = installments[1];
        await _cardTransactions.Received(1).UpdateAsync(UserId, item.Id, Arg.Is<UpdateCreditCardTransactionRequestDto>(request =>
            request.CategoryId == home.Id
            && request.TotalAmount == item.TotalAmount
            && request.PurchaseDate == item.PurchaseDate
            && request.Description == item.Description));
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
    public async Task ConfirmAsync_WhenInvoiceClosedAfterProposal_ShouldThrowConflict()
    {
        // Arrange
        var shopping = _scenario.AddCategory(UserId, "Compras");
        var home = _scenario.AddCategory(UserId, "Casa");
        var installments = _scenario.AddCardPurchase(UserId, shopping.Id, installments: 2);
        var action = _scenario.AddAction(UserId, installments[0].Id, AssistantTransactionSource.Card, shopping.Id, home);
        _scenario.Invoices.Single(i => i.Id == installments[0].InvoiceId).Status = InvoiceStatus.Closed;

        // Act & Assert
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => CreateService().ConfirmAsync(UserId, action.Id));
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
}
