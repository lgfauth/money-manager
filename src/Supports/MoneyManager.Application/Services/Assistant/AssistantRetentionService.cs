using Microsoft.Extensions.Logging;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>Quantidades apagadas por uma execução da retenção do assistente.</summary>
public sealed record AssistantRetentionResult(long Conversations, long Messages, long PendingActions, int Batches);

public interface IAssistantRetentionService
{
    /// <summary>
    /// Apaga fisicamente as conversas do assistente (inclusive as excluídas pelo usuário) cuja última
    /// mensagem é anterior a <paramref name="cutoffUtc"/>, junto com as mensagens e as propostas
    /// delas. Conversa com mensagem recente fica inteira, mesmo com mensagens antigas.
    /// </summary>
    Task<AssistantRetentionResult> PurgeInactiveConversationsAsync(DateTime cutoffUtc, CancellationToken cancellationToken);
}

/// <summary>
/// Retenção das conversas do assistente (especificação 009), executada pelo
/// <c>AssistantRetentionWorker</c>. Trabalha em lotes e apaga primeiro as propostas e as mensagens e
/// por último a conversa: se uma execução parar no meio, a conversa ainda existe e a próxima
/// execução termina o serviço.
/// </summary>
public class AssistantRetentionService : IAssistantRetentionService
{
    /// <summary>Conversas apagadas por lote.</summary>
    public const int BatchSize = 200;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<AssistantRetentionService> _logger;

    public AssistantRetentionService(IUnitOfWork unitOfWork, ILogger<AssistantRetentionService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<AssistantRetentionResult> PurgeInactiveConversationsAsync(DateTime cutoffUtc, CancellationToken cancellationToken)
    {
        long conversations = 0, messages = 0, pendingActions = 0;
        var batches = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var ids = await _unitOfWork.AssistantConversations.GetIdsInactiveBeforeAsync(cutoffUtc, BatchSize);
            if (ids.Count == 0)
                break;

            batches++;
            pendingActions += await _unitOfWork.AssistantPendingActions.DeleteByConversationIdsAsync(ids);
            messages += await _unitOfWork.AssistantMessages.DeleteByConversationIdsAsync(ids);
            var deleted = await _unitOfWork.AssistantConversations.DeleteManyByIdsAsync(ids);
            conversations += deleted;

            // Lote incompleto é o último; nada apagado evita repetir os mesmos ids para sempre
            if (ids.Count < BatchSize || deleted == 0)
                break;
        }

        _logger.LogInformation(
            "Retenção do assistente: {Conversations} conversas, {Messages} mensagens e {PendingActions} propostas apagadas em {Batches} lotes",
            conversations, messages, pendingActions, batches);

        return new AssistantRetentionResult(conversations, messages, pendingActions, batches);
    }
}
