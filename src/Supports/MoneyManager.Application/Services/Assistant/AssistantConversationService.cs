using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantConversationService
{
    /// <summary>Conversas não excluídas do usuário, da mais recente para a mais antiga, paginadas.</summary>
    Task<PagedResultDto<AssistantConversationResponseDto>> GetConversationsAsync(string userId, int page, int pageSize);

    /// <summary>
    /// Mensagens da conversa em ordem cronológica (até <see cref="AssistantConversationService.MaxHistoryMessages"/>
    /// mais recentes), com tabelas, cartões de confirmação (com a situação atual) e avaliação. Conversa inexistente, excluída ou de outro usuário:
    /// <see cref="KeyNotFoundException"/>.
    /// </summary>
    Task<AssistantConversationHistoryResponseDto> GetMessagesAsync(string userId, string conversationId);

    /// <summary>Renomeia a conversa (título já validado). Conversa não encontrada: <see cref="KeyNotFoundException"/>.</summary>
    Task<AssistantConversationResponseDto> RenameAsync(string userId, string conversationId, string title);

    /// <summary>Exclui a conversa (soft delete). Conversa não encontrada: <see cref="KeyNotFoundException"/>.</summary>
    Task DeleteAsync(string userId, string conversationId);

    /// <summary>
    /// Grava a avaliação de uma resposta do assistente do usuário, substituindo a anterior. Mensagem
    /// inexistente, de outro usuário ou de conversa excluída: <see cref="KeyNotFoundException"/>;
    /// pergunta do usuário (não é resposta): <see cref="InvalidOperationException"/>.
    /// </summary>
    Task<AssistantFeedbackResponseDto> SetFeedbackAsync(string userId, string messageId, AssistantFeedbackRequestDto request);
}

/// <summary>
/// Conversas e avaliações do assistente: listar, abrir, renomear, excluir e avaliar respostas.
/// Todas as rotas exigem premium ativo, como a pergunta, e filtram pelo usuário do JWT.
/// </summary>
public class AssistantConversationService : IAssistantConversationService
{
    /// <summary>Mensagens mais recentes devolvidas ao abrir uma conversa.</summary>
    public const int MaxHistoryMessages = 200;

    public const string ConversationNotFoundMessage = "Conversa não encontrada.";
    public const string MessageNotFoundMessage = "Mensagem não encontrada.";
    public const string OnlyAnswersMessage = "Só as respostas do assistente podem ser avaliadas.";

    /// <summary>Motivos rápidos do 👎.</summary>
    public static readonly IReadOnlyList<string> FeedbackReasons = ["wrong", "misunderstood", "slow", "other"];

    private readonly IUnitOfWork _unitOfWork;
    private readonly ISubscriptionService _subscriptionService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssistantConversationService> _logger;

    public AssistantConversationService(
        IUnitOfWork unitOfWork,
        ISubscriptionService subscriptionService,
        TimeProvider timeProvider,
        ILogger<AssistantConversationService> logger)
    {
        _unitOfWork = unitOfWork;
        _subscriptionService = subscriptionService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<PagedResultDto<AssistantConversationResponseDto>> GetConversationsAsync(string userId, int page, int pageSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        var (items, totalCount) = await _unitOfWork.AssistantConversations.GetPageByUserAsync(userId, (page - 1) * pageSize, pageSize);

        return new PagedResultDto<AssistantConversationResponseDto>
        {
            Items = items.Select(MapConversation).ToList(),
            TotalCount = (int)Math.Min(totalCount, int.MaxValue),
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<AssistantConversationHistoryResponseDto> GetMessagesAsync(string userId, string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        var conversation = await LoadConversationAsync(userId, conversationId);
        var messages = await _unitOfWork.AssistantMessages.GetRecentByConversationAsync(userId, conversation.Id, MaxHistoryMessages);

        // Situação atual dos cartões de confirmação; a proposta pendente vencida já pode ter sido
        // apagada pelo índice TTL e aparece como expirada
        var actionIds = messages.SelectMany(message => message.ActionProposals).Select(proposal => proposal.ActionId).Distinct().ToList();
        var actions = actionIds.Count == 0
            ? new Dictionary<string, AssistantPendingAction>()
            : (await _unitOfWork.AssistantPendingActions.GetByIdsAsync(userId, actionIds)).ToDictionary(action => action.Id);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        return new AssistantConversationHistoryResponseDto
        {
            Conversation = MapConversation(conversation),
            Messages = messages.Select(message => MapMessage(message, actions, now)).ToList()
        };
    }

    public async Task<AssistantConversationResponseDto> RenameAsync(string userId, string conversationId, string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        var conversation = await LoadConversationAsync(userId, conversationId);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var normalizedTitle = title.Trim();

        if (!await _unitOfWork.AssistantConversations.UpdateTitleAsync(conversation.Id, userId, normalizedTitle, now))
            throw new KeyNotFoundException(ConversationNotFoundMessage);

        conversation.Title = normalizedTitle;
        conversation.UpdatedAt = now;
        _logger.LogInformation("Conversa do assistente renomeada: {ConversationId}", conversation.Id);
        return MapConversation(conversation);
    }

    public async Task DeleteAsync(string userId, string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        if (!IsValidId(conversationId)
            || !await _unitOfWork.AssistantConversations.SoftDeleteAsync(conversationId, userId, _timeProvider.GetUtcNow().UtcDateTime))
            throw new KeyNotFoundException(ConversationNotFoundMessage);

        _logger.LogInformation("Conversa do assistente excluída: {ConversationId}", conversationId);
    }

    public async Task<AssistantFeedbackResponseDto> SetFeedbackAsync(string userId, string messageId, AssistantFeedbackRequestDto request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(request);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        if (!IsValidId(messageId))
            throw new KeyNotFoundException(MessageNotFoundMessage);

        var message = await _unitOfWork.AssistantMessages.GetByIdAsync(messageId);
        if (message is null || message.UserId != userId || message.IsDeleted)
            throw new KeyNotFoundException(MessageNotFoundMessage);

        // Mensagem de conversa excluída também não é encontrada
        var conversation = IsValidId(message.ConversationId)
            ? await _unitOfWork.AssistantConversations.GetByIdAsync(message.ConversationId)
            : null;
        if (conversation is null || conversation.UserId != userId || conversation.IsDeleted)
            throw new KeyNotFoundException(MessageNotFoundMessage);

        if (message.Role != AssistantMessageRole.Assistant)
            throw new InvalidOperationException(OnlyAnswersMessage);

        TryParseRating(request.Rating, out var rating);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var feedback = new AssistantFeedback
        {
            Rating = rating,
            // O motivo só existe no 👎
            Reason = rating == AssistantFeedbackRating.Down && !string.IsNullOrWhiteSpace(request.Reason)
                ? request.Reason.Trim().ToLowerInvariant()
                : null,
            Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim(),
            CreatedAt = message.Feedback?.CreatedAt ?? now,
            UpdatedAt = now
        };

        await _unitOfWork.AssistantMessages.SetFeedbackAsync(message.Id, userId, feedback);

        // Sem o comentário no log: é texto livre do usuário
        _logger.LogInformation(
            "Resposta do assistente avaliada: mensagem {MessageId}, {Rating}, motivo {Reason}, com comentário {HasComment}",
            message.Id, feedback.Rating, feedback.Reason, feedback.Comment is not null);

        return MapFeedback(message.Id, feedback);
    }

    /// <summary>Aceita <c>up</c> e <c>down</c>, sem diferenciar maiúsculas.</summary>
    public static bool TryParseRating(string? value, out AssistantFeedbackRating rating)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "up":
                rating = AssistantFeedbackRating.Up;
                return true;
            case "down":
                rating = AssistantFeedbackRating.Down;
                return true;
            default:
                rating = default;
                return false;
        }
    }

    private async Task<AssistantConversation> LoadConversationAsync(string userId, string conversationId)
    {
        if (!IsValidId(conversationId))
            throw new KeyNotFoundException(ConversationNotFoundMessage);

        var conversation = await _unitOfWork.AssistantConversations.GetByIdAsync(conversationId);
        if (conversation is null || conversation.UserId != userId || conversation.IsDeleted)
            throw new KeyNotFoundException(ConversationNotFoundMessage);

        return conversation;
    }

    private static bool IsValidId(string? id) => ObjectId.TryParse(id, out _);

    private static AssistantConversationResponseDto MapConversation(AssistantConversation conversation) => new()
    {
        Id = conversation.Id,
        Title = conversation.Title,
        MessageCount = conversation.MessageCount,
        LastMessageAt = conversation.LastMessageAt,
        CreatedAt = conversation.CreatedAt
    };

    private static AssistantConversationMessageResponseDto MapMessage(
        AssistantMessage message,
        IReadOnlyDictionary<string, AssistantPendingAction> actions,
        DateTime nowUtc) => new()
    {
        Id = message.Id,
        Role = message.Role.ToString(),
        Content = message.Content,
        Status = message.Status.ToString(),
        CreatedAt = message.CreatedAt,
        DisplayBlocks = message.DisplayBlocks.Select(AssistantService.MapDisplayBlock).ToList(),
        PendingActions = message.ActionProposals
            .Select(proposal => AssistantActionService.Map(proposal, message.Id, actions.GetValueOrDefault(proposal.ActionId), nowUtc))
            .ToList(),
        Feedback = message.Feedback is null ? null : MapFeedback(message.Id, message.Feedback)
    };

    private static AssistantFeedbackResponseDto MapFeedback(string messageId, AssistantFeedback feedback) => new()
    {
        MessageId = messageId,
        Rating = feedback.Rating == AssistantFeedbackRating.Up ? "up" : "down",
        Reason = feedback.Reason,
        Comment = feedback.Comment,
        CreatedAt = feedback.CreatedAt,
        UpdatedAt = feedback.UpdatedAt
    };
}
