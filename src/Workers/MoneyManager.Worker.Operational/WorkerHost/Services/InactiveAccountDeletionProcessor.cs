using MoneyManager.Application.Services;

namespace TransactionSchedulerWorker.WorkerHost.Services;

/// <summary>
/// Ponte entre o worker e o <see cref="IInactiveAccountDeletionProcessingService"/>: aplica as regras
/// fixas do processamento (pedido preso após 10 minutos, até 3 execuções, até 5 pedidos por ciclo) e o
/// relógio.
/// </summary>
internal sealed class InactiveAccountDeletionProcessor(
    IInactiveAccountDeletionProcessingService processingService,
    ITimeProvider timeProvider)
{
    internal static readonly InactiveAccountDeletionProcessingSettings Settings = new();

    public Task<bool> HasPendingWorkAsync() =>
        processingService.HasPendingWorkAsync(timeProvider.GetUtcNow().UtcDateTime, Settings);

    public Task<InactiveAccountDeletionProcessingSummary> ProcessAsync(CancellationToken cancellationToken) =>
        processingService.ProcessPendingAsync(timeProvider.GetUtcNow().UtcDateTime, Settings, cancellationToken);
}
