using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantConversationServiceTests
{
    private const string UserId = "user-a";
    private const string OtherUserId = "user-b";
    private const string ConversationId = "64b7f0c2a1b2c3d4e5f60718";
    private const string AnswerId = "64b7f0c2a1b2c3d4e5f60720";
    private const string QuestionId = "64b7f0c2a1b2c3d4e5f60719";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantConversationRepository _conversations = Substitute.For<IAssistantConversationRepository>();
    private readonly IAssistantMessageRepository _messages = Substitute.For<IAssistantMessageRepository>();
    private readonly ISubscriptionService _subscriptions = Substitute.For<ISubscriptionService>();

    private readonly AssistantConversation _conversation = new()
    {
        Id = ConversationId,
        UserId = UserId,
        Title = "Gastos de outubro",
        MessageCount = 2,
        LastMessageAt = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc),
        CreatedAt = new DateTime(2026, 11, 30, 9, 59, 0, DateTimeKind.Utc)
    };

    private readonly AssistantMessage _answer = new()
    {
        Id = AnswerId,
        ConversationId = ConversationId,
        UserId = UserId,
        Role = AssistantMessageRole.Assistant,
        Content = "Você gastou R$ 10,00.",
        Status = AssistantMessageStatus.Ok
    };

    public AssistantConversationServiceTests()
    {
        _unitOfWork.AssistantConversations.Returns(_conversations);
        _unitOfWork.AssistantMessages.Returns(_messages);
        _conversations.GetByIdAsync(ConversationId).Returns(_ => _conversation);
        _messages.GetByIdAsync(AnswerId).Returns(_ => _answer);
    }

    private AssistantConversationService CreateService() => new(
        _unitOfWork, _subscriptions, new FixedTimeProvider(Now), NullLogger<AssistantConversationService>.Instance);

    // --- Lista ---

    [Fact]
    public async Task GetConversationsAsync_ShouldReturnRequestedPageWithTotal()
    {
        // Arrange
        _conversations.GetPageByUserAsync(UserId, 20, 10).Returns(([_conversation], 21L));

        // Act
        var page = await CreateService().GetConversationsAsync(UserId, 3, 10);

        // Assert
        var item = Assert.Single(page.Items);
        Assert.Equal(ConversationId, item.Id);
        Assert.Equal("Gastos de outubro", item.Title);
        Assert.Equal(2, item.MessageCount);
        Assert.Equal(21, page.TotalCount);
        Assert.Equal(3, page.Page);
        Assert.Equal(3, page.TotalPages);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public async Task GetConversationsAsync_WithoutPremium_ShouldThrow()
    {
        // Arrange
        _subscriptions.EnsurePremiumAccessAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => CreateService().GetConversationsAsync(UserId, 1, 20));
        await _conversations.DidNotReceiveWithAnyArgs().GetPageByUserAsync(default!, default, default);
    }

    // --- Histórico ---

    [Fact]
    public async Task GetMessagesAsync_ShouldShowConfirmationCardsWithCurrentStatus()
    {
        // Arrange: três cartões — confirmado, pendente vencido (ainda no banco) e apagado pelo TTL
        var nowUtc = Now.UtcDateTime;
        AssistantActionProposal Proposal(string id, string description) => new()
        {
            ActionId = id,
            Payload = new AssistantRecategorizationPayload
            {
                Source = AssistantTransactionSource.Card,
                Description = description,
                Amount = 900m,
                Installments = 3,
                FromCategoryName = "Compras",
                ToCategoryName = "Casa"
            },
            ExpiresAt = nowUtc.AddMinutes(-30)
        };
        const string confirmedId = "64b7f0c2a1b2c3d4e5f60730";
        const string expiredId = "64b7f0c2a1b2c3d4e5f60731";
        const string purgedId = "64b7f0c2a1b2c3d4e5f60732";
        _answer.ActionProposals = [Proposal(confirmedId, "Geladeira"), Proposal(expiredId, "Uber"), Proposal(purgedId, "Mercado")];
        _messages.GetRecentByConversationAsync(UserId, ConversationId, AssistantConversationService.MaxHistoryMessages).Returns([_answer]);

        var actions = Substitute.For<IAssistantPendingActionRepository>();
        actions.GetByIdsAsync(UserId, Arg.Is<IReadOnlyCollection<string>>(ids => ids.Count == 3))
            .Returns(
            [
                new AssistantPendingAction
                {
                    Id = confirmedId, UserId = UserId, MessageId = AnswerId, Status = AssistantPendingActionStatus.Confirmed,
                    ResolvedAt = nowUtc.AddMinutes(-35), ExpiresAt = nowUtc.AddMinutes(-30), Payload = Proposal(confirmedId, "Geladeira").Payload
                },
                new AssistantPendingAction
                {
                    Id = expiredId, UserId = UserId, MessageId = AnswerId, Status = AssistantPendingActionStatus.Pending,
                    ExpiresAt = nowUtc.AddMinutes(-30), Payload = Proposal(expiredId, "Uber").Payload
                }
            ]);
        _unitOfWork.AssistantPendingActions.Returns(actions);

        // Act
        var history = await CreateService().GetMessagesAsync(UserId, ConversationId);

        // Assert
        var cards = Assert.Single(history.Messages).PendingActions;
        Assert.Collection(cards,
            card =>
            {
                Assert.Equal("Confirmed", card.Status);
                Assert.Equal("Geladeira", card.Description);
                Assert.Equal(3, card.Installments);
                Assert.Equal("Card", card.Source);
                Assert.Equal(AnswerId, card.MessageId);
            },
            card => Assert.Equal("Expired", card.Status),
            card =>
            {
                Assert.Equal("Expired", card.Status);
                Assert.Equal("Mercado", card.Description);
                Assert.Equal("Casa", card.ToCategoryName);
            });
    }

    [Fact]
    public async Task GetMessagesAsync_WithBatchProposals_ShouldShowItemsWithTheirStatus()
    {
        // Arrange: um lote confirmado em parte (ainda no banco) e um lote apagado pelo TTL
        var nowUtc = Now.UtcDateTime;
        static AssistantRecategorizationItem Item(string transactionId, string description) => new()
        {
            Payload = new AssistantRecategorizationPayload
            {
                Source = AssistantTransactionSource.Account,
                TransactionId = transactionId,
                Description = description,
                Amount = 27.40m,
                FromCategoryName = "Sem categoria",
                ToCategoryName = "Transporte"
            }
        };
        const string confirmedId = "64b7f0c2a1b2c3d4e5f60740";
        const string purgedId = "64b7f0c2a1b2c3d4e5f60741";
        _answer.ActionProposals =
        [
            new AssistantActionProposal
            {
                ActionId = confirmedId, Type = AssistantPendingActionType.RecategorizeBatch, ExpiresAt = nowUtc.AddMinutes(-30),
                Items = [Item("64b7f0c2a1b2c3d4e5f60750", "UBER *TRIP"), Item("64b7f0c2a1b2c3d4e5f60751", "METRO SP")]
            },
            new AssistantActionProposal
            {
                ActionId = purgedId, Type = AssistantPendingActionType.RecategorizeBatch, ExpiresAt = nowUtc.AddMinutes(-30),
                Items = [Item("64b7f0c2a1b2c3d4e5f60752", "99 POP")]
            }
        ];
        _messages.GetRecentByConversationAsync(UserId, ConversationId, AssistantConversationService.MaxHistoryMessages).Returns([_answer]);

        var applied = Item("64b7f0c2a1b2c3d4e5f60750", "UBER *TRIP");
        applied.Status = AssistantRecategorizationItemStatus.Applied;
        var failed = Item("64b7f0c2a1b2c3d4e5f60751", "METRO SP");
        failed.Status = AssistantRecategorizationItemStatus.Failed;
        failed.FailureMessage = "A categoria da transação mudou depois da proposta.";
        var actions = Substitute.For<IAssistantPendingActionRepository>();
        actions.GetByIdsAsync(UserId, Arg.Any<IReadOnlyCollection<string>>())
            .Returns(
            [
                new AssistantPendingAction
                {
                    Id = confirmedId, UserId = UserId, MessageId = AnswerId, Type = AssistantPendingActionType.RecategorizeBatch,
                    Status = AssistantPendingActionStatus.Confirmed, ResolvedAt = nowUtc.AddMinutes(-35),
                    ExpiresAt = nowUtc.AddMinutes(-30), Items = [applied, failed]
                }
            ]);
        _unitOfWork.AssistantPendingActions.Returns(actions);

        // Act
        var history = await CreateService().GetMessagesAsync(UserId, ConversationId);

        // Assert: o lote do banco traz a situação de cada item
        var cards = Assert.Single(history.Messages).PendingActions;
        Assert.Collection(cards,
            card =>
            {
                Assert.Equal("RecategorizeBatch", card.Type);
                Assert.Equal("Confirmed", card.Status);
                Assert.Equal(string.Empty, card.Source);
                Assert.Equal(["Applied", "Failed"], card.Items.Select(item => item.Status));
                Assert.Equal("A categoria da transação mudou depois da proposta.", card.Items[1].FailureMessage);
                Assert.Equal("METRO SP", card.Items[1].Description);
            },
            card =>
            {
                // Apagado pelo TTL: expirado, com os itens da cópia guardada na resposta
                Assert.Equal("Expired", card.Status);
                var item = Assert.Single(card.Items);
                Assert.Equal("99 POP", item.Description);
                Assert.Equal("64b7f0c2a1b2c3d4e5f60752", item.TransactionId);
                Assert.Equal("Pending", item.Status);
            });
    }

    [Fact]
    public async Task GetMessagesAsync_WithoutProposals_ShouldNotQueryPendingActions()
    {
        // Arrange
        _messages.GetRecentByConversationAsync(UserId, ConversationId, AssistantConversationService.MaxHistoryMessages).Returns([_answer]);
        var actions = Substitute.For<IAssistantPendingActionRepository>();
        _unitOfWork.AssistantPendingActions.Returns(actions);

        // Act
        var history = await CreateService().GetMessagesAsync(UserId, ConversationId);

        // Assert
        Assert.Empty(Assert.Single(history.Messages).PendingActions);
        await actions.DidNotReceiveWithAnyArgs().GetByIdsAsync(default!, default!);
    }

    [Fact]
    public async Task GetMessagesAsync_ShouldReturnTextsTablesAndFeedbackInOrder()
    {
        // Arrange
        _answer.DisplayBlocks =
        [
            new AssistantDisplayBlock
            {
                ToolName = "buscar_transacoes",
                Title = "Transações",
                Columns = [new AssistantDisplayColumn { Key = "amount", Label = "Valor", Kind = "money" }],
                Rows = [new() { ["amount"] = "10.00" }],
                Source = new AssistantDisplaySource { ItemCount = 1, Tab = "bank" }
            }
        ];
        _answer.Feedback = new AssistantFeedback { Rating = AssistantFeedbackRating.Down, Reason = "wrong", Comment = "Valor errado" };
        var question = new AssistantMessage
        {
            Id = QuestionId, ConversationId = ConversationId, UserId = UserId,
            Role = AssistantMessageRole.User, Content = "Quanto gastei?", Status = AssistantMessageStatus.Ok
        };
        _messages.GetRecentByConversationAsync(UserId, ConversationId, AssistantConversationService.MaxHistoryMessages)
            .Returns([question, _answer]);

        // Act
        var history = await CreateService().GetMessagesAsync(UserId, ConversationId);

        // Assert
        Assert.Equal("Gastos de outubro", history.Conversation.Title);
        Assert.Collection(history.Messages,
            m =>
            {
                Assert.Equal("User", m.Role);
                Assert.Equal("Quanto gastei?", m.Content);
                Assert.Null(m.Feedback);
            },
            m =>
            {
                Assert.Equal("Assistant", m.Role);
                Assert.Equal("Ok", m.Status);
                var block = Assert.Single(m.DisplayBlocks);
                Assert.Equal("10.00", block.Rows[0]["amount"]);
                Assert.Equal("bank", block.Source!.Tab);
                Assert.Equal("down", m.Feedback!.Rating);
                Assert.Equal("wrong", m.Feedback.Reason);
            });
    }

    public static TheoryData<string, Action<AssistantConversation>> HiddenConversations => new()
    {
        { ConversationId, c => c.UserId = OtherUserId },
        { ConversationId, c => c.IsDeleted = true },
        { "64b7f0c2a1b2c3d4e5f60799", _ => { } },
        { "id-invalido", _ => { } }
    };

    [Theory]
    [MemberData(nameof(HiddenConversations))]
    public async Task ConversationRoutes_ForForeignDeletedOrUnknownConversation_ShouldThrowNotFound(
        string conversationId, Action<AssistantConversation> change)
    {
        // Arrange
        change(_conversation);
        var service = CreateService();

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.GetMessagesAsync(UserId, conversationId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.RenameAsync(UserId, conversationId, "Novo"));
        await _conversations.DidNotReceiveWithAnyArgs().UpdateTitleAsync(default!, default!, default!, default);
        await _messages.DidNotReceiveWithAnyArgs().GetRecentByConversationAsync(default!, default!, default);
    }

    // --- Renomear e excluir ---

    [Fact]
    public async Task RenameAsync_ShouldUpdateOnlyTheTitle()
    {
        // Arrange
        _conversations.UpdateTitleAsync(ConversationId, UserId, "Mercado de novembro", Now.UtcDateTime).Returns(true);

        // Act
        var renamed = await CreateService().RenameAsync(UserId, ConversationId, "  Mercado de novembro  ");

        // Assert
        Assert.Equal("Mercado de novembro", renamed.Title);
        await _conversations.Received(1).UpdateTitleAsync(ConversationId, UserId, "Mercado de novembro", Now.UtcDateTime);
        await _conversations.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task RenameAsync_WhenDeletedMeanwhile_ShouldThrowNotFound()
    {
        // Arrange: a conversa foi excluída entre a leitura e a atualização
        _conversations.UpdateTitleAsync(ConversationId, UserId, Arg.Any<string>(), Arg.Any<DateTime>()).Returns(false);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().RenameAsync(UserId, ConversationId, "Novo"));
    }

    [Fact]
    public async Task DeleteAsync_ShouldSoftDeleteConversationOfUser()
    {
        // Arrange
        _conversations.SoftDeleteAsync(ConversationId, UserId, Now.UtcDateTime).Returns(true);

        // Act
        await CreateService().DeleteAsync(UserId, ConversationId);

        // Assert
        await _conversations.Received(1).SoftDeleteAsync(ConversationId, UserId, Now.UtcDateTime);
        await _conversations.DidNotReceiveWithAnyArgs().DeleteAsync(default!);
    }

    [Theory]
    [InlineData(ConversationId)]
    [InlineData("id-invalido")]
    public async Task DeleteAsync_WhenNothingToDelete_ShouldThrowNotFound(string conversationId)
    {
        // Arrange: outro usuário, já excluída ou inexistente — o filtro do repositório não encontra
        _conversations.SoftDeleteAsync(Arg.Any<string>(), UserId, Arg.Any<DateTime>()).Returns(false);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().DeleteAsync(UserId, conversationId));
    }

    // --- Avaliação ---

    [Fact]
    public async Task SetFeedbackAsync_WithDown_ShouldStoreReasonAndComment()
    {
        // Act
        var result = await CreateService().SetFeedbackAsync(UserId, AnswerId,
            new AssistantFeedbackRequestDto { Rating = "DOWN", Reason = " Wrong ", Comment = "  O total está errado.  " });

        // Assert
        Assert.Equal("down", result.Rating);
        Assert.Equal("wrong", result.Reason);
        Assert.Equal("O total está errado.", result.Comment);
        await _messages.Received(1).SetFeedbackAsync(AnswerId, UserId, Arg.Is<AssistantFeedback>(f =>
            f.Rating == AssistantFeedbackRating.Down && f.Reason == "wrong" && f.Comment == "O total está errado."
            && f.CreatedAt == Now.UtcDateTime && f.UpdatedAt == Now.UtcDateTime));
    }

    [Fact]
    public async Task SetFeedbackAsync_WithUp_ShouldIgnoreReason()
    {
        // Act
        var result = await CreateService().SetFeedbackAsync(UserId, AnswerId,
            new AssistantFeedbackRequestDto { Rating = "up", Reason = "wrong" });

        // Assert
        Assert.Equal("up", result.Rating);
        Assert.Null(result.Reason);
        Assert.Null(result.Comment);
    }

    [Fact]
    public async Task SetFeedbackAsync_WhenChangingRating_ShouldReplaceKeepingFirstDate()
    {
        // Arrange
        var firstRating = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        _answer.Feedback = new AssistantFeedback { Rating = AssistantFeedbackRating.Down, Reason = "slow", CreatedAt = firstRating };

        // Act
        await CreateService().SetFeedbackAsync(UserId, AnswerId, new AssistantFeedbackRequestDto { Rating = "up" });

        // Assert
        await _messages.Received(1).SetFeedbackAsync(AnswerId, UserId, Arg.Is<AssistantFeedback>(f =>
            f.Rating == AssistantFeedbackRating.Up && f.Reason == null && f.CreatedAt == firstRating && f.UpdatedAt == Now.UtcDateTime));
    }

    [Fact]
    public async Task SetFeedbackAsync_OnUserQuestion_ShouldRefuse()
    {
        // Arrange
        _answer.Role = AssistantMessageRole.User;

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService().SetFeedbackAsync(UserId, AnswerId, new AssistantFeedbackRequestDto { Rating = "up" }));
        Assert.Equal(AssistantConversationService.OnlyAnswersMessage, ex.Message);
        await _messages.DidNotReceiveWithAnyArgs().SetFeedbackAsync(default!, default!, default!);
    }

    public static TheoryData<string, Action<AssistantMessage, AssistantConversation>> HiddenMessages => new()
    {
        { AnswerId, (m, _) => m.UserId = OtherUserId },
        { AnswerId, (m, _) => m.IsDeleted = true },
        { AnswerId, (_, c) => c.IsDeleted = true },
        { "64b7f0c2a1b2c3d4e5f60799", (_, _) => { } },
        { "id-invalido", (_, _) => { } }
    };

    [Theory]
    [MemberData(nameof(HiddenMessages))]
    public async Task SetFeedbackAsync_ForForeignDeletedOrUnknownMessage_ShouldThrowNotFound(
        string messageId, Action<AssistantMessage, AssistantConversation> change)
    {
        // Arrange
        change(_answer, _conversation);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => CreateService().SetFeedbackAsync(UserId, messageId, new AssistantFeedbackRequestDto { Rating = "up" }));
        await _messages.DidNotReceiveWithAnyArgs().SetFeedbackAsync(default!, default!, default!);
    }

    [Fact]
    public async Task SetFeedbackAsync_WithoutPremium_ShouldThrow()
    {
        // Arrange
        _subscriptions.EnsurePremiumAccessAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(
            () => CreateService().SetFeedbackAsync(UserId, AnswerId, new AssistantFeedbackRequestDto { Rating = "up" }));
    }

    // --- Validators ---

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(5, 50, true)]
    [InlineData(0, 20, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 51, false)]
    public void ListValidator_ShouldAcceptPagesAndSizesInRange(int page, int pageSize, bool valid)
    {
        Assert.Equal(valid, new AssistantConversationListValidator()
            .Validate(new AssistantConversationListRequestDto { Page = page, PageSize = pageSize }).IsValid);
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("  título com espaços  ", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void RenameValidator_ShouldRequireTitle(string title, bool valid)
    {
        Assert.Equal(valid, new AssistantConversationRenameValidator()
            .Validate(new AssistantConversationRenameRequestDto { Title = title }).IsValid);
    }

    [Fact]
    public void RenameValidator_ShouldAcceptSixtyAndRejectSixtyOneCharacters()
    {
        var validator = new AssistantConversationRenameValidator();
        Assert.True(validator.Validate(new AssistantConversationRenameRequestDto { Title = new string('t', 60) }).IsValid);
        var result = validator.Validate(new AssistantConversationRenameRequestDto { Title = new string('t', 61) });
        Assert.Contains("O título deve ter no máximo 60 caracteres.", result.Errors.Select(e => e.ErrorMessage));
    }

    [Theory]
    [InlineData("up", null, null, true)]
    [InlineData("down", "misunderstood", "comentário", true)]
    [InlineData("down", null, null, true)]
    [InlineData("up", "qualquer", null, true)]
    [InlineData("down", "chato", null, false)]
    [InlineData("meh", null, null, false)]
    [InlineData("", null, null, false)]
    public void FeedbackValidator_ShouldCheckRatingAndReason(string rating, string? reason, string? comment, bool valid)
    {
        Assert.Equal(valid, new AssistantFeedbackValidator()
            .Validate(new AssistantFeedbackRequestDto { Rating = rating, Reason = reason, Comment = comment }).IsValid);
    }

    [Fact]
    public void FeedbackValidator_ShouldLimitCommentToFiveHundredCharacters()
    {
        var validator = new AssistantFeedbackValidator();
        Assert.True(validator.Validate(new AssistantFeedbackRequestDto { Rating = "down", Comment = new string('c', 500) }).IsValid);
        Assert.False(validator.Validate(new AssistantFeedbackRequestDto { Rating = "down", Comment = new string('c', 501) }).IsValid);
    }
}
