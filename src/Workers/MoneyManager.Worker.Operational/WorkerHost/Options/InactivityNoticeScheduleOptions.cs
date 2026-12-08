using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;

namespace TransactionSchedulerWorker.WorkerHost.Options;

/// <summary>
/// Agenda e regras dos avisos de ausência para usuários inativos (seção
/// <c>InactivityNoticeSchedule</c>, especificação 014). Os padrões são os da definição: lembrete aos 45
/// dias, aviso final aos 60, 7 dias entre os dois, exclusão possível 15 dias depois do aviso final e
/// até 50 e-mails por execução, às 10h de Brasília. Valores fora da faixa impedem a subida do Worker
/// (<see cref="InactivityNoticeScheduleOptionsValidation"/>).
/// </summary>
public sealed class InactivityNoticeScheduleOptions
{
    public const string SectionName = "InactivityNoticeSchedule";
    public const int MinLoopDelaySeconds = 5;
    public const int MaxLoopDelaySeconds = 3600;

    public string? TimeZoneId { get; init; } = "E. South America Standard Time";

    public int Hour { get; init; } = 10;

    public int Minute { get; init; } = 0;

    public int LoopDelaySeconds { get; init; } = 60;

    /// <summary>Dias sem acesso para o lembrete.</summary>
    public int ReminderDays { get; init; } = 45;

    /// <summary>Dias sem acesso para o aviso final; maior que <see cref="ReminderDays"/>.</summary>
    public int FinalNoticeDays { get; init; } = 60;

    /// <summary>Dias mínimos entre o lembrete e o aviso final do mesmo ciclo.</summary>
    public int MinDaysBetweenNotices { get; init; } = 7;

    /// <summary>Dias depois do aviso final a partir dos quais a conta pode ser excluída.</summary>
    public int DeletionGraceDays { get; init; } = 15;

    /// <summary>E-mails enfileirados por execução (lembretes e avisos finais somados).</summary>
    public int MaxEmailsPerRun { get; init; } = 50;

    /// <summary>Regras para o <see cref="IInactivityNoticeService"/>.</summary>
    public InactivityNoticeSettings ToSettings() => new()
    {
        ReminderDays = ReminderDays,
        FinalNoticeDays = FinalNoticeDays,
        MinDaysBetweenNotices = MinDaysBetweenNotices,
        DeletionGraceDays = DeletionGraceDays,
        MaxEmailsPerRun = MaxEmailsPerRun,
    };

    /// <summary>Problemas da configuração, com o nome da seção; vazio quando ela é válida.</summary>
    public IReadOnlyList<string> GetValidationErrors()
    {
        var errors = new List<string>();

        if (Hour is < 0 or > 23)
            errors.Add("Hour deve estar entre 0 e 23.");

        if (Minute is < 0 or > 59)
            errors.Add("Minute deve estar entre 0 e 59.");

        if (LoopDelaySeconds is < MinLoopDelaySeconds or > MaxLoopDelaySeconds)
            errors.Add($"LoopDelaySeconds deve estar entre {MinLoopDelaySeconds} e {MaxLoopDelaySeconds}.");

        if (!string.IsNullOrWhiteSpace(TimeZoneId) && !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out _))
            errors.Add($"TimeZoneId '{TimeZoneId}' não foi encontrado.");

        errors.AddRange(ToSettings().GetValidationErrors());

        return errors.Select(error => $"{SectionName}:{error}").ToList();
    }
}

/// <summary>Validação na subida com as mensagens de <see cref="InactivityNoticeScheduleOptions.GetValidationErrors"/>.</summary>
internal sealed class InactivityNoticeScheduleOptionsValidation : IValidateOptions<InactivityNoticeScheduleOptions>
{
    public ValidateOptionsResult Validate(string? name, InactivityNoticeScheduleOptions options)
    {
        var errors = options.GetValidationErrors();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
