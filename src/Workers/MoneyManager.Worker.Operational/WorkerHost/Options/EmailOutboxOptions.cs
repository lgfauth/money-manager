using System.ComponentModel.DataAnnotations;

namespace TransactionSchedulerWorker.WorkerHost.Options;

/// <summary>
/// Opções do worker da fila de e-mails (seção "EmailOutbox"). Provedor e remetente ficam na seção
/// "Email" (<see cref="MoneyManager.Application.Services.Email.EmailOptions"/>).
/// </summary>
public sealed class EmailOutboxOptions
{
    public const string SectionName = "EmailOutbox";

    /// <summary>Intervalo entre verificações da fila.</summary>
    [Range(1, 3600)]
    public int PollIntervalSeconds { get; init; } = 15;

    /// <summary>Tentativas de envio antes da falha definitiva em erros temporários do provedor.</summary>
    [Range(1, 20)]
    public int MaxAttempts { get; init; } = 5;

    /// <summary>Item em envio há mais que isto (Worker derrubado) volta para a fila.</summary>
    [Range(1, 1440)]
    public int StuckAfterMinutes { get; init; } = 10;

    /// <summary>Máximo de e-mails enviados em cada ciclo.</summary>
    [Range(1, 500)]
    public int MaxItemsPerCycle { get; init; } = 20;
}
