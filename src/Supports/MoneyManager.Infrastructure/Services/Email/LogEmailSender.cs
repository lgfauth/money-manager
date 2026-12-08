using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services.Email;

namespace MoneyManager.Infrastructure.Services.Email;

/// <summary>
/// Provedor <c>Log</c>: não envia nada, só registra que um e-mail do tipo seria enviado, com o ID do
/// item da fila e o ID do usuário. Usado em desenvolvimento e enquanto o domínio não estiver
/// verificado no Resend. Nunca registra endereço, assunto, conteúdo ou valor de cabeçalho (só os nomes).
/// </summary>
public sealed class LogEmailSender : IEmailSender
{
    private readonly ILogger<LogEmailSender> _logger;

    public LogEmailSender(ILogger<LogEmailSender> logger)
    {
        _logger = logger;
    }

    public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        // Só os nomes dos cabeçalhos: o valor do List-Unsubscribe tem o token de desativação
        var headerNames = message.Headers is { Count: > 0 } headers
            ? string.Join(", ", headers.Keys.Order(StringComparer.OrdinalIgnoreCase))
            : "-";

        _logger.LogInformation(
            "E-mail {EmailType} não enviado (provedor Log): item {OutboxItemId}, usuário {UserId}, cabeçalhos {HeaderNames}",
            message.Type, message.OutboxItemId, message.UserId ?? "-", headerNames);

        return Task.FromResult(EmailSendResult.Sent());
    }
}
