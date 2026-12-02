using System.ComponentModel.DataAnnotations;

namespace TransactionSchedulerWorker.WorkerHost.Options;

/// <summary>
/// Agenda e prazo da retenção das conversas do assistente (seção <c>AssistantRetentionSchedule</c>).
/// </summary>
public sealed class AssistantRetentionScheduleOptions
{
    public const string SectionName = "AssistantRetentionSchedule";
    public const int MinRetentionMonths = 1;
    public const int MaxRetentionMonths = 120;

    public string? TimeZoneId { get; init; }

    [Range(0, 23)]
    public int Hour { get; init; } = 4;

    [Range(0, 59)]
    public int Minute { get; init; } = 0;

    [Range(5, 3600)]
    public int LoopDelaySeconds { get; init; } = 60;

    /// <summary>
    /// Conversas sem mensagem há mais que estes meses são apagadas. Padrão: 12. Fora da faixa, o
    /// Worker não sobe (validação no registro das opções).
    /// </summary>
    [Range(MinRetentionMonths, MaxRetentionMonths)]
    public int RetentionMonths { get; init; } = 12;
}
