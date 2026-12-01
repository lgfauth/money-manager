namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Cota diária de perguntas ao assistente esgotada (dia do calendário de Brasília).
/// Respondida com 429 pelo <c>ExceptionHandlingMiddleware</c>; a mensagem traz o horário de renovação.
/// </summary>
public class AssistantQuotaExceededException : Exception
{
    public AssistantQuotaExceededException(int dailyQuota, DateTime resetsAtUtc, string message)
        : base(message)
    {
        DailyQuota = dailyQuota;
        ResetsAtUtc = resetsAtUtc;
    }

    /// <summary>Perguntas permitidas por dia.</summary>
    public int DailyQuota { get; }

    /// <summary>Instante (UTC) em que a cota renova: meia-noite do dia seguinte em Brasília.</summary>
    public DateTime ResetsAtUtc { get; }
}
