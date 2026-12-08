namespace MoneyManager.Application.Services;

/// <summary>
/// Regras dos avisos de ausência (especificação 014): marcos em dias, intervalo entre o lembrete e
/// o aviso final, prazo para a exclusão e limite de e-mails por execução.
/// </summary>
public sealed class InactivityNoticeSettings
{
    public const int MaxDays = 3650;
    public const int MaxEmailsPerRunLimit = 1000;

    /// <summary>Dias sem acesso para o lembrete.</summary>
    public int ReminderDays { get; set; } = 45;

    /// <summary>Dias sem acesso para o aviso final; maior que <see cref="ReminderDays"/>.</summary>
    public int FinalNoticeDays { get; set; } = 60;

    /// <summary>Dias mínimos entre o lembrete e o aviso final do mesmo ciclo.</summary>
    public int MinDaysBetweenNotices { get; set; } = 7;

    /// <summary>Dias depois do aviso final a partir dos quais a conta pode ser excluída.</summary>
    public int DeletionGraceDays { get; set; } = 15;

    /// <summary>E-mails enfileirados por execução, somando lembretes e avisos finais.</summary>
    public int MaxEmailsPerRun { get; set; } = 50;

    /// <summary>Problemas da configuração; vazio quando ela é válida.</summary>
    public IReadOnlyList<string> GetValidationErrors()
    {
        var errors = new List<string>();

        if (ReminderDays < 1 || ReminderDays > MaxDays)
            errors.Add($"ReminderDays deve estar entre 1 e {MaxDays}.");

        if (FinalNoticeDays <= ReminderDays || FinalNoticeDays > MaxDays)
            errors.Add($"FinalNoticeDays deve ser maior que ReminderDays e no máximo {MaxDays}.");

        if (MinDaysBetweenNotices < 0 || MinDaysBetweenNotices > MaxDays)
            errors.Add($"MinDaysBetweenNotices deve estar entre 0 e {MaxDays}.");

        if (DeletionGraceDays < 1 || DeletionGraceDays > MaxDays)
            errors.Add($"DeletionGraceDays deve estar entre 1 e {MaxDays}.");

        if (MaxEmailsPerRun < 1 || MaxEmailsPerRun > MaxEmailsPerRunLimit)
            errors.Add($"MaxEmailsPerRun deve estar entre 1 e {MaxEmailsPerRunLimit}.");

        return errors;
    }
}
