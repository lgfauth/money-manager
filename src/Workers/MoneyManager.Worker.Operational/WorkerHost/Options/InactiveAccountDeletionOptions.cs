namespace TransactionSchedulerWorker.WorkerHost.Options;

/// <summary>
/// Opções do worker dos pedidos de exclusão de contas inativas (seção "InactiveAccountDeletion",
/// especificação 015). O prazo do pedido preso e o limite de execuções ficam no código
/// (<see cref="MoneyManager.Application.Services.InactiveAccountDeletionProcessingSettings"/>).
/// </summary>
public sealed class InactiveAccountDeletionOptions
{
    public const string SectionName = "InactiveAccountDeletion";

    public const int MinPollIntervalSeconds = 1;
    public const int MaxPollIntervalSeconds = 3600;

    /// <summary>Intervalo entre verificações dos pedidos; validado na subida.</summary>
    public int PollIntervalSeconds { get; init; } = 15;

    /// <summary>Se o intervalo está na faixa aceita.</summary>
    public bool IsValid() => PollIntervalSeconds is >= MinPollIntervalSeconds and <= MaxPollIntervalSeconds;
}
