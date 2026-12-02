using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantRetentionServiceTests
{
    private static readonly DateTime Cutoff = new(2025, 12, 2, 0, 0, 0, DateTimeKind.Utc);

    private readonly List<AssistantConversation> _conversations = [];
    private readonly List<AssistantMessage> _messages = [];
    private readonly List<AssistantPendingAction> _actions = [];
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantConversationRepository _conversationRepository = Substitute.For<IAssistantConversationRepository>();
    private readonly IAssistantMessageRepository _messageRepository = Substitute.For<IAssistantMessageRepository>();
    private readonly IAssistantPendingActionRepository _actionRepository = Substitute.For<IAssistantPendingActionRepository>();

    public AssistantRetentionServiceTests()
    {
        // Repositórios em memória com os mesmos filtros dos reais
        _conversationRepository.GetIdsInactiveBeforeAsync(Arg.Any<DateTime>(), Arg.Any<int>())
            .Returns(call => _conversations
                .Where(c => c.LastMessageAt < call.ArgAt<DateTime>(0))
                .OrderBy(c => c.LastMessageAt)
                .Take(call.ArgAt<int>(1))
                .Select(c => c.Id)
                .ToList());
        _conversationRepository.DeleteManyByIdsAsync(Arg.Any<IReadOnlyCollection<string>>())
            .Returns(call => (long)_conversations.RemoveAll(c => call.Arg<IReadOnlyCollection<string>>().Contains(c.Id)));
        _messageRepository.DeleteByConversationIdsAsync(Arg.Any<IReadOnlyCollection<string>>())
            .Returns(call => (long)_messages.RemoveAll(m => call.Arg<IReadOnlyCollection<string>>().Contains(m.ConversationId)));
        _actionRepository.DeleteByConversationIdsAsync(Arg.Any<IReadOnlyCollection<string>>())
            .Returns(call => (long)_actions.RemoveAll(a => call.Arg<IReadOnlyCollection<string>>().Contains(a.ConversationId)));

        _unitOfWork.AssistantConversations.Returns(_conversationRepository);
        _unitOfWork.AssistantMessages.Returns(_messageRepository);
        _unitOfWork.AssistantPendingActions.Returns(_actionRepository);
    }

    private AssistantRetentionService CreateService() => new(_unitOfWork, NullLogger<AssistantRetentionService>.Instance);

    /// <summary>Conversa com a última mensagem em <paramref name="lastMessageAt"/>, duas mensagens e uma proposta.</summary>
    private AssistantConversation AddConversation(DateTime lastMessageAt, DateTime? firstMessageAt = null, bool isDeleted = false)
    {
        var conversation = new AssistantConversation
        {
            Id = ObjectId.GenerateNewId().ToString(),
            UserId = "user-a",
            LastMessageAt = lastMessageAt,
            IsDeleted = isDeleted
        };
        _conversations.Add(conversation);
        _messages.Add(new AssistantMessage { ConversationId = conversation.Id, CreatedAt = firstMessageAt ?? lastMessageAt });
        _messages.Add(new AssistantMessage { ConversationId = conversation.Id, CreatedAt = lastMessageAt });
        _actions.Add(new AssistantPendingAction { ConversationId = conversation.Id });
        return conversation;
    }

    [Fact]
    public async Task PurgeInactiveConversationsAsync_ShouldDeleteOnlyConversationsInactiveBeforeCutoffWithTheirData()
    {
        // Arrange
        var old = AddConversation(Cutoff.AddDays(-30));
        var oldDeletedByUser = AddConversation(Cutoff.AddMonths(-3), isDeleted: true);
        var recent = AddConversation(Cutoff.AddDays(1));
        var exactlyAtCutoff = AddConversation(Cutoff);

        // Act
        var result = await CreateService().PurgeInactiveConversationsAsync(Cutoff, CancellationToken.None);

        // Assert
        Assert.Equal(2, result.Conversations);
        Assert.Equal(4, result.Messages);
        Assert.Equal(2, result.PendingActions);
        Assert.Equal(1, result.Batches);
        Assert.Equal(new HashSet<string> { recent.Id, exactlyAtCutoff.Id }, _conversations.Select(c => c.Id).ToHashSet());
        Assert.DoesNotContain(_messages, m => m.ConversationId == old.Id || m.ConversationId == oldDeletedByUser.Id);
        Assert.DoesNotContain(_actions, a => a.ConversationId == old.Id || a.ConversationId == oldDeletedByUser.Id);
    }

    [Fact]
    public async Task PurgeInactiveConversationsAsync_WithRecentConversationHavingOldMessages_ShouldKeepEverything()
    {
        // Arrange: conversa começada há dois anos e continuada ontem
        var conversation = AddConversation(Cutoff.AddMonths(11), firstMessageAt: Cutoff.AddMonths(-12));

        // Act
        var result = await CreateService().PurgeInactiveConversationsAsync(Cutoff, CancellationToken.None);

        // Assert
        Assert.Equal(new AssistantRetentionResult(0, 0, 0, 0), result);
        Assert.Single(_conversations);
        Assert.Equal(2, _messages.Count(m => m.ConversationId == conversation.Id));
        Assert.Single(_actions);
        await _messageRepository.DidNotReceiveWithAnyArgs().DeleteByConversationIdsAsync(default!);
    }

    [Fact]
    public async Task PurgeInactiveConversationsAsync_WithMoreThanOneBatch_ShouldDeleteAllInBatches()
    {
        // Arrange
        for (var i = 0; i < AssistantRetentionService.BatchSize + 5; i++)
            AddConversation(Cutoff.AddMinutes(-1 - i));

        // Act
        var result = await CreateService().PurgeInactiveConversationsAsync(Cutoff, CancellationToken.None);

        // Assert
        Assert.Equal(AssistantRetentionService.BatchSize + 5, result.Conversations);
        Assert.Equal(2, result.Batches);
        Assert.Empty(_conversations);
        Assert.Empty(_messages);
        Assert.Empty(_actions);
    }

    [Fact]
    public async Task PurgeInactiveConversationsAsync_ShouldDeleteDataBeforeTheConversation()
    {
        // Arrange: se a execução parar no meio, a conversa ainda existe para a próxima terminar
        AddConversation(Cutoff.AddDays(-1));
        var order = new List<string>();
        _actionRepository.When(r => r.DeleteByConversationIdsAsync(Arg.Any<IReadOnlyCollection<string>>())).Do(_ => order.Add("actions"));
        _messageRepository.When(r => r.DeleteByConversationIdsAsync(Arg.Any<IReadOnlyCollection<string>>())).Do(_ => order.Add("messages"));
        _conversationRepository.When(r => r.DeleteManyByIdsAsync(Arg.Any<IReadOnlyCollection<string>>())).Do(_ => order.Add("conversations"));

        // Act
        await CreateService().PurgeInactiveConversationsAsync(Cutoff, CancellationToken.None);

        // Assert
        Assert.Equal(["actions", "messages", "conversations"], order);
    }

    [Fact]
    public async Task PurgeInactiveConversationsAsync_WhenNothingIsDeleted_ShouldStopInsteadOfLooping()
    {
        // Arrange: um lote cheio que o banco não apaga não pode prender o job
        for (var i = 0; i < AssistantRetentionService.BatchSize; i++)
            AddConversation(Cutoff.AddDays(-1));
        _conversationRepository.DeleteManyByIdsAsync(Arg.Any<IReadOnlyCollection<string>>()).Returns(0L);

        // Act
        var result = await CreateService().PurgeInactiveConversationsAsync(Cutoff, CancellationToken.None);

        // Assert
        Assert.Equal(1, result.Batches);
        Assert.Equal(0, result.Conversations);
    }

    [Fact]
    public async Task PurgeInactiveConversationsAsync_WhenCancelled_ShouldThrowBeforeDeleting()
    {
        // Arrange
        AddConversation(Cutoff.AddDays(-1));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService().PurgeInactiveConversationsAsync(Cutoff, cancellation.Token));
        Assert.Single(_conversations);
    }
}
