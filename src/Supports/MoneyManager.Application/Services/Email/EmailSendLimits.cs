namespace MoneyManager.Application.Services.Email;

/// <summary>
/// Limites de envio de e-mails pedidos pelo usuário, por finalidade: no máximo 1 a cada
/// <see cref="MinInterval"/> e <see cref="MaxPerWindow"/> em <see cref="Window"/>. Contados nos
/// itens de <c>email_outbox</c> do mesmo tipo e usuário (o e-mail do cadastro e o da troca de e-mail
/// também contam).
/// </summary>
public static class EmailSendLimits
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(3);

    public const int MaxPerWindow = 5;

    /// <summary>Janela móvel do limite diário.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>
    /// Tempo de espera até o próximo envio ser aceito, ou <c>null</c> se já pode enviar.
    /// <paramref name="recentCreatedAt"/> são as datas dos envios desde <c>now - Window</c>, em
    /// qualquer ordem.
    /// </summary>
    public static TimeSpan? GetRetryAfter(IEnumerable<DateTime> recentCreatedAt, DateTime nowUtc)
    {
        var recent = recentCreatedAt
            .Where(createdAt => createdAt > nowUtc - Window)
            .OrderByDescending(createdAt => createdAt)
            .ToList();

        if (recent.Count == 0)
            return null;

        var wait = TimeSpan.Zero;

        var intervalEndsAt = recent[0] + MinInterval;
        if (intervalEndsAt > nowUtc)
            wait = intervalEndsAt - nowUtc;

        // Com o limite atingido, é preciso que o 5º envio mais recente saia da janela
        if (recent.Count >= MaxPerWindow)
        {
            var windowEndsAt = recent[MaxPerWindow - 1] + Window;
            if (windowEndsAt - nowUtc > wait)
                wait = windowEndsAt - nowUtc;
        }

        return wait > TimeSpan.Zero ? wait : null;
    }
}
