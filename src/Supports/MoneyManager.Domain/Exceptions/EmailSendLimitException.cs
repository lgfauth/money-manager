namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Limite de envio de e-mails do usuário atingido (1 a cada 3 minutos e 5 por dia, por finalidade).
/// Respondida com 429 pelo <c>ExceptionHandlingMiddleware</c>, com o tempo de espera no corpo e no
/// cabeçalho <c>Retry-After</c>.
/// </summary>
public class EmailSendLimitException : Exception
{
    public const string ErrorCode = "email_send_limit";

    public EmailSendLimitException(TimeSpan retryAfter)
        : base(BuildMessage(retryAfter))
    {
        RetryAfter = retryAfter < TimeSpan.Zero ? TimeSpan.Zero : retryAfter;
    }

    /// <summary>Tempo até o próximo envio ser aceito.</summary>
    public TimeSpan RetryAfter { get; }

    /// <summary>Tempo de espera em segundos, arredondado para cima (mínimo 1).</summary>
    public int RetryAfterSeconds => Math.Max(1, (int)Math.Ceiling(RetryAfter.TotalSeconds));

    private static string BuildMessage(TimeSpan retryAfter)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
        if (minutes < 60)
            return minutes == 1
                ? "Aguarde 1 minuto para pedir um novo e-mail."
                : $"Aguarde {minutes} minutos para pedir um novo e-mail.";

        var hours = (int)Math.Ceiling(retryAfter.TotalHours);
        return hours == 1
            ? "Você atingiu o limite de envios. Tente de novo em 1 hora."
            : $"Você atingiu o limite de envios. Tente de novo em {hours} horas.";
    }
}
