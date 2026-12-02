using Microsoft.Extensions.Options;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Observability;
using TransactionSchedulerWorker.WorkerHost.Options;

namespace TransactionSchedulerWorker.WorkerHost.Services;

/// <summary>
/// Apaga as conversas do assistente sem mensagem há mais que
/// <see cref="AssistantRetentionScheduleOptions.RetentionMonths"/> meses, com as mensagens e as
/// propostas delas (<see cref="IAssistantRetentionService"/>). O registro da execução leva só o
/// prazo e as contagens, nunca conteúdo de conversa.
/// </summary>
internal sealed class AssistantRetentionProcessor(
    IProcessLogger processLogger,
    IAssistantRetentionService retentionService,
    IOptions<AssistantRetentionScheduleOptions> options,
    ITimeProvider timeProvider)
{
    public async Task ProcessAsync(CancellationToken cancellationToken)
    {
        var retentionMonths = options.Value.RetentionMonths;
        var cutoffUtc = timeProvider.GetUtcNow().UtcDateTime.AddMonths(-retentionMonths);

        processLogger.AddStep("Iniciando retenção de conversas do assistente", new Dictionary<string, object?>
        {
            ["retentionMonths"] = retentionMonths,
            ["cutoffUtc"] = cutoffUtc.ToString("O")
        });

        var result = await retentionService.PurgeInactiveConversationsAsync(cutoffUtc, cancellationToken);

        processLogger.AddStep("Retenção de conversas do assistente finalizada", new Dictionary<string, object?>
        {
            ["conversationsDeleted"] = result.Conversations,
            ["messagesDeleted"] = result.Messages,
            ["pendingActionsDeleted"] = result.PendingActions,
            ["batches"] = result.Batches
        });
    }
}
