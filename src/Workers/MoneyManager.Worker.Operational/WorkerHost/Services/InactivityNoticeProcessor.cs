using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;
using MoneyManager.Observability;
using TransactionSchedulerWorker.WorkerHost.Options;

namespace TransactionSchedulerWorker.WorkerHost.Services;

/// <summary>
/// Uma execução dos avisos de ausência (especificação 014): monta as regras de
/// <see cref="InactivityNoticeScheduleOptions"/> e chama o <see cref="IInactivityNoticeService"/>, que
/// seleciona os candidatos, reserva o envio no controle e enfileira os e-mails. O registro da execução
/// leva só as regras e as contagens, nunca e-mail, nome ou token.
/// </summary>
internal sealed class InactivityNoticeProcessor(
    IProcessLogger processLogger,
    IInactivityNoticeService inactivityNoticeService,
    IOptions<InactivityNoticeScheduleOptions> options,
    ITimeProvider timeProvider)
{
    public async Task<InactivityNoticeRunResult> ProcessAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value.ToSettings();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        processLogger.AddStep("Iniciando avisos de ausência", new Dictionary<string, object?>
        {
            ["nowUtc"] = nowUtc.ToString("O"),
            ["reminderDays"] = settings.ReminderDays,
            ["finalNoticeDays"] = settings.FinalNoticeDays,
            ["minDaysBetweenNotices"] = settings.MinDaysBetweenNotices,
            ["deletionGraceDays"] = settings.DeletionGraceDays,
            ["maxEmailsPerRun"] = settings.MaxEmailsPerRun
        });

        var result = await inactivityNoticeService.ProcessAsync(settings, nowUtc, cancellationToken);

        var counts = new Dictionary<string, object?>
        {
            ["remindersQueued"] = result.RemindersQueued,
            ["finalNoticesQueued"] = result.FinalNoticesQueued,
            ["pendingForNextRun"] = result.PendingForNextRun,
            ["failures"] = result.Failures
        };

        if (result.Failures > 0)
        {
            // A reserva desses avisos foi desfeita: eles voltam a ser candidatos na próxima execução
            processLogger.AddWarning("Avisos de ausência que não entraram na fila", new Dictionary<string, object?>
            {
                ["failures"] = result.Failures
            });
        }

        processLogger.AddStep("Avisos de ausência finalizados", counts);
        return result;
    }
}
