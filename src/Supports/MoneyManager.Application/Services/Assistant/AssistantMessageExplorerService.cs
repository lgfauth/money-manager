using MongoDB.Bson;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantMessageExplorerService
{
    /// <summary>
    /// Respostas do assistente com os filtros combinados (já validados por
    /// <c>AssistantAdminMessageListValidator</c>), da mais recente para a mais antiga, sem conteúdo.
    /// O usuário aparece pelo id e pelo e-mail mascarado.
    /// </summary>
    Task<PagedResultDto<AssistantAdminMessageItemDto>> GetMessagesAsync(AssistantAdminMessageListRequestDto request);

    /// <summary>
    /// Detalhe de uma resposta, com a pergunta, as chamadas de ferramenta, a resposta, tokens,
    /// custo, versão do prompt e avaliação. Id inválido, inexistente ou que não seja de uma resposta
    /// lança <see cref="KeyNotFoundException"/>. A auditoria fica a cargo da API do Backoffice.
    /// </summary>
    Task<AssistantAdminMessageDetailDto> GetMessageDetailAsync(string messageId);
}

/// <summary>
/// Explorador de conversas do assistente no Backoffice (especificação 009). A lista não traz texto
/// da pergunta, da resposta, dos argumentos nem do comentário; o conteúdo só sai pelo detalhe.
/// </summary>
public class AssistantMessageExplorerService : IAssistantMessageExplorerService
{
    private readonly IUnitOfWork _unitOfWork;

    public AssistantMessageExplorerService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<PagedResultDto<AssistantAdminMessageItemDto>> GetMessagesAsync(AssistantAdminMessageListRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var filter = new AssistantAnswerAdminFilter
        {
            FromUtc = request.From is { } from ? AssistantCalendar.StartOfDayUtc(from) : null,
            ToUtc = request.To is { } to ? AssistantCalendar.StartOfDayUtc(to.AddDays(1)) : null,
            Status = request.Status is null ? null : Enum.Parse<AssistantMessageStatus>(request.Status),
            Rating = request.Rating switch
            {
                "up" => AssistantFeedbackRating.Up,
                "down" => AssistantFeedbackRating.Down,
                _ => null
            },
            WithoutRating = request.Rating == "none",
            ToolName = string.IsNullOrWhiteSpace(request.Tool) ? null : request.Tool.Trim(),
            UserId = string.IsNullOrWhiteSpace(request.UserId) ? null : request.UserId.Trim()
        };

        var (items, total) = await _unitOfWork.AssistantMessages.GetAnswersForAdminAsync(
            filter, (request.Page - 1) * request.PageSize, request.PageSize);
        var emails = await LoadMaskedEmailsAsync(items.Select(message => message.UserId));

        return new PagedResultDto<AssistantAdminMessageItemDto>
        {
            Items = items.Select(message => new AssistantAdminMessageItemDto
            {
                Id = message.Id,
                ConversationId = message.ConversationId,
                CreatedAt = message.CreatedAt,
                UserId = message.UserId,
                MaskedEmail = emails.GetValueOrDefault(message.UserId),
                Status = message.Status.ToString(),
                ErrorCode = message.ErrorCode,
                Rating = RatingName(message.Feedback),
                FeedbackReason = message.Feedback?.Reason,
                Tools = message.ToolCalls.Select(call => call.Name).Distinct(StringComparer.Ordinal).ToList(),
                CostUsd = message.CostUsd,
                LatencyMs = message.LatencyMs,
                Iterations = message.Iterations,
                PromptVersion = message.PromptVersion,
                Model = message.Model
            }).ToList(),
            TotalCount = (int)Math.Min(total, int.MaxValue),
            Page = request.Page,
            PageSize = request.PageSize
        };
    }

    public async Task<AssistantAdminMessageDetailDto> GetMessageDetailAsync(string messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId) || !ObjectId.TryParse(messageId, out _))
            throw new KeyNotFoundException("Mensagem não encontrada.");

        var answer = await _unitOfWork.AssistantMessages.GetByIdAsync(messageId);
        if (answer is null || answer.Role != AssistantMessageRole.Assistant)
            throw new KeyNotFoundException("Mensagem não encontrada.");

        var question = await _unitOfWork.AssistantMessages.GetQuestionForAnswerAsync(answer.ConversationId, answer.UserId, answer.CreatedAt);
        var emails = await LoadMaskedEmailsAsync([answer.UserId]);

        return new AssistantAdminMessageDetailDto
        {
            Id = answer.Id,
            ConversationId = answer.ConversationId,
            UserId = answer.UserId,
            MaskedEmail = emails.GetValueOrDefault(answer.UserId),
            Question = question?.Content,
            QuestionAt = question?.CreatedAt,
            Answer = answer.Content,
            AnsweredAt = answer.CreatedAt,
            Status = answer.Status.ToString(),
            ErrorCode = answer.ErrorCode,
            ToolCalls = answer.ToolCalls.Select(call => new AssistantAdminToolCallDto
            {
                Name = call.Name,
                ArgumentsJson = call.ArgumentsJson,
                ResultSummary = call.ResultSummary,
                IsSuccess = call.IsSuccess,
                ErrorCode = call.ErrorCode,
                DurationMs = call.DurationMs
            }).ToList(),
            Model = answer.Model,
            PromptVersion = answer.PromptVersion,
            InputTokens = answer.InputTokens,
            OutputTokens = answer.OutputTokens,
            CacheCreationInputTokens = answer.CacheCreationInputTokens,
            CacheReadInputTokens = answer.CacheReadInputTokens,
            CostUsd = answer.CostUsd,
            LatencyMs = answer.LatencyMs,
            Iterations = answer.Iterations,
            Feedback = answer.Feedback is null
                ? null
                : new AssistantAdminFeedbackDto
                {
                    Rating = RatingName(answer.Feedback)!,
                    Reason = answer.Feedback.Reason,
                    Comment = answer.Feedback.Comment,
                    CreatedAt = answer.Feedback.CreatedAt,
                    UpdatedAt = answer.Feedback.UpdatedAt
                }
        };
    }

    /// <summary>
    /// E-mail mascarado: as duas primeiras letras, <c>***</c> e o domínio (<c>lu***@gmail.com</c>).
    /// Sem domínio válido, só <c>***</c>.
    /// </summary>
    public static string MaskEmail(string? email)
    {
        var value = email?.Trim() ?? string.Empty;
        var at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1)
            return "***";

        var local = value[..at];
        return $"{local[..Math.Min(2, local.Length)]}***{value[at..]}";
    }

    private async Task<Dictionary<string, string>> LoadMaskedEmailsAsync(IEnumerable<string> userIds)
    {
        var emails = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var userId in userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal))
        {
            var user = ObjectId.TryParse(userId, out _) ? await _unitOfWork.Users.GetByIdAsync(userId) : null;
            if (user is not null)
                emails[userId] = MaskEmail(user.Email);
        }

        return emails;
    }

    private static string? RatingName(AssistantFeedback? feedback) => feedback?.Rating switch
    {
        AssistantFeedbackRating.Up => "up",
        AssistantFeedbackRating.Down => "down",
        _ => null
    };
}
