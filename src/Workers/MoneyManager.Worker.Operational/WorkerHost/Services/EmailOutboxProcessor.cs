using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;
using TransactionSchedulerWorker.WorkerHost.Options;

namespace TransactionSchedulerWorker.WorkerHost.Services;

/// <summary>
/// Ponte entre o worker e o <see cref="IEmailOutboxProcessingService"/>: aplica as opções e o relógio.
/// </summary>
internal sealed class EmailOutboxProcessor(
    IEmailOutboxProcessingService processingService,
    IOptions<EmailOutboxOptions> options,
    ITimeProvider timeProvider)
{
    private readonly EmailOutboxProcessingSettings _settings = new()
    {
        MaxAttempts = options.Value.MaxAttempts,
        StuckAfter = TimeSpan.FromMinutes(options.Value.StuckAfterMinutes),
        MaxItemsPerCycle = options.Value.MaxItemsPerCycle,
    };

    public Task<bool> HasPendingWorkAsync() =>
        processingService.HasPendingWorkAsync(timeProvider.GetUtcNow().UtcDateTime, _settings);

    public Task<EmailOutboxProcessingSummary> ProcessAsync(CancellationToken cancellationToken) =>
        processingService.ProcessPendingAsync(timeProvider.GetUtcNow().UtcDateTime, _settings, cancellationToken);
}
