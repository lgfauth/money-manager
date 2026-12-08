using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoneyManager.Infrastructure.WorkerControl;
using MoneyManager.Observability;
using TransactionSchedulerWorker.WorkerHost.Options;

namespace TransactionSchedulerWorker.WorkerHost.Services;

/// <summary>
/// Agenda diária dos avisos de ausência para usuários inativos (especificação 014), no padrão do
/// <see cref="AssistantRetentionWorker"/>: roda uma vez por dia no horário de
/// <see cref="InactivityNoticeScheduleOptions"/> (ajustável pelo Backoffice), aceita <c>run-now</c>,
/// <c>pause</c> e <c>resume</c> pela fila de comandos e registra cada execução no processo
/// <see cref="ProcessName"/>. Pausado, não envia nada e recusa o <c>run-now</c>.
/// </summary>
internal sealed class InactivityNoticeWorker(
    ILogger<InactivityNoticeWorker> logger,
    IOptions<WorkerOptions> options,
    IOptions<InactivityNoticeScheduleOptions> scheduleOptions,
    ITimeProvider timeProvider,
    WorkerCommandQueueService commandQueue,
    IServiceScopeFactory scopeFactory) : BackgroundService
{
    /// <summary>Nome do processo em <c>worker_process_logs</c>, usado também pelo Backoffice.</summary>
    public const string ProcessName = "InactivityNotices";

    private readonly WorkerOptions _options = options.Value;
    private readonly InactivityNoticeScheduleOptions _schedule = scheduleOptions.Value;
    private readonly DailyRunTracker _tracker = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "InactivityNoticeWorker INICIADO — Agendado para {Hour:00}:{Minute:00} ({TimeZone}) | Loop: {LoopDelay}s | Limite: {MaxEmails} e-mails",
            _schedule.Hour, _schedule.Minute, _schedule.TimeZoneId ?? "Local",
            _schedule.LoopDelaySeconds, _schedule.MaxEmailsPerRun);

        while (!stoppingToken.IsCancellationRequested)
        {
            var loopDelaySeconds = _schedule.LoopDelaySeconds;

            try
            {
                var runtimeSchedule = await commandQueue.GetScheduleStateAsync(nameof(InactivityNoticeWorker));
                var effectiveTimeZoneId = runtimeSchedule?.TimeZoneId ?? _schedule.TimeZoneId;
                var effectiveHour = runtimeSchedule?.Hour ?? _schedule.Hour;
                var effectiveMinute = runtimeSchedule?.Minute ?? _schedule.Minute;
                loopDelaySeconds = runtimeSchedule?.LoopDelaySeconds ?? _schedule.LoopDelaySeconds;

                var claimedCommand = await commandQueue.ClaimNextCommandAsync(nameof(InactivityNoticeWorker), nameof(InactivityNoticeWorker));
                if (claimedCommand != null)
                {
                    if (string.Equals(claimedCommand.CommandType, "pause", StringComparison.OrdinalIgnoreCase))
                    {
                        await commandQueue.SetPausedStateAsync(nameof(InactivityNoticeWorker), true, nameof(InactivityNoticeWorker));
                        await commandQueue.CompleteAsync(claimedCommand.CommandId, true, null);
                    }
                    else if (string.Equals(claimedCommand.CommandType, "resume", StringComparison.OrdinalIgnoreCase))
                    {
                        await commandQueue.SetPausedStateAsync(nameof(InactivityNoticeWorker), false, nameof(InactivityNoticeWorker));
                        await commandQueue.CompleteAsync(claimedCommand.CommandId, true, null);
                    }
                    else if (string.Equals(claimedCommand.CommandType, "run-now", StringComparison.OrdinalIgnoreCase))
                    {
                        var pauseState = await commandQueue.GetPauseStateAsync(nameof(InactivityNoticeWorker));
                        if (pauseState.IsPaused)
                        {
                            await commandQueue.CompleteAsync(claimedCommand.CommandId, false, "Job pausado");
                        }
                        else
                        {
                            var runNowResult = await RunOnceAsync(timeProvider.GetUtcNow(), stoppingToken, "run-now");
                            await commandQueue.CompleteAsync(claimedCommand.CommandId, runNowResult.Success, runNowResult.ErrorMessage);
                        }
                    }
                }

                var isPaused = (await commandQueue.GetPauseStateAsync(nameof(InactivityNoticeWorker))).IsPaused;
                if (!isPaused)
                {
                    var nowUtc = timeProvider.GetUtcNow();
                    var dueRunUtc = GetLastDueRunUtc(nowUtc, ResolveTimeZone(effectiveTimeZoneId), effectiveHour, effectiveMinute);

                    if (_tracker.ShouldRun(dueRunUtc, effectiveTimeZoneId, effectiveHour, effectiveMinute))
                        await RunOnceAsync(nowUtc, stoppingToken, "schedule");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro inesperado no loop do InactivityNoticeWorker.");
            }

            try
            {
                await timeProvider.Delay(TimeSpan.FromSeconds(loopDelaySeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        logger.LogInformation("InactivityNoticeWorker finalizado.");
    }

    private async Task<(bool Success, string? ErrorMessage)> RunOnceAsync(DateTimeOffset runStartedAtUtc, CancellationToken stoppingToken, string triggerType)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var processLogger = scope.ServiceProvider.GetRequiredService<IProcessLogger>();
        var processor = scope.ServiceProvider.GetRequiredService<InactivityNoticeProcessor>();

        processLogger.Start(ProcessName, new Dictionary<string, object?>
        {
            ["source"] = "Worker",
            ["worker"] = nameof(InactivityNoticeWorker),
            ["triggerType"] = triggerType,
            ["triggeredAt"] = runStartedAtUtc.ToString("O")
        });

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(_options.ExecutionTimeoutMinutes));

            await processor.ProcessAsync(timeoutCts.Token);
            processLogger.Finish(success: true);
            return (true, null);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            processLogger.AddWarning("Processo cancelado por desligamento do host");
            processLogger.Finish(success: false);
            throw;
        }
        catch (OperationCanceledException ex)
        {
            processLogger.AddWarning($"Processo cancelado por timeout ({_options.ExecutionTimeoutMinutes} min)");
            processLogger.Finish(success: false, exception: ex);
            return (false, ex.Message);
        }
        catch (Exception ex)
        {
            processLogger.Finish(success: false, exception: ex);
            return (false, ex.Message);
        }
    }

    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
        => string.IsNullOrWhiteSpace(timeZoneId) ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    /// <summary>
    /// Decide quando a execução agendada roda: só quando o horário do dia vence com o worker já de pé.
    /// Na subida e a cada mudança de horário ou fuso pelo Backoffice, o horário vencido mais recente
    /// vira a referência sem rodar. Sem isso, mudar o horário faria o job rodar na hora, antes do
    /// horário novo (o horário vencido calculado deixa de ser igual ao guardado).
    /// </summary>
    internal sealed class DailyRunTracker
    {
        private DateTimeOffset? _lastDueRunUtc;
        private (string? TimeZoneId, int Hour, int Minute)? _schedule;

        /// <summary>
        /// <c>true</c> quando <paramref name="dueRunUtc"/> é um horário novo do mesmo agendamento; nesse
        /// caso ele já fica registrado, para não rodar de novo mesmo que a execução falhe.
        /// </summary>
        public bool ShouldRun(DateTimeOffset dueRunUtc, string? timeZoneId, int hour, int minute)
        {
            var schedule = (timeZoneId, hour, minute);
            if (_lastDueRunUtc is null || _schedule != schedule)
            {
                _lastDueRunUtc = dueRunUtc;
                _schedule = schedule;
                return false;
            }

            if (_lastDueRunUtc == dueRunUtc)
                return false;

            _lastDueRunUtc = dueRunUtc;
            return true;
        }
    }

    /// <summary>
    /// Horário de execução mais recente que já venceu, em UTC: o de hoje (no fuso informado) se ele já
    /// passou, senão o de ontem. O job roda quando esse valor muda, então roda uma vez por dia.
    /// </summary>
    internal static DateTimeOffset GetLastDueRunUtc(DateTimeOffset nowUtc, TimeZoneInfo timeZone, int hour, int minute)
    {
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
        var runToday = new DateTimeOffset(nowLocal.Date.AddHours(hour).AddMinutes(minute), nowLocal.Offset);
        var dueRunLocal = nowLocal >= runToday ? runToday : runToday.AddDays(-1);
        return dueRunLocal.ToUniversalTime();
    }
}
