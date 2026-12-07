using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services.Email;

namespace MoneyManager.Infrastructure.Services.Email;

/// <summary>
/// Provedor <c>Log</c>: não envia nada, só registra que um e-mail do tipo seria enviado, com o ID do
/// item da fila e o ID do usuário. Usado em desenvolvimento e enquanto o domínio não estiver
/// verificado no Resend. Nunca registra endereço, assunto ou conteúdo.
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
        _logger.LogInformation(
            "E-mail {EmailType} não enviado (provedor Log): item {OutboxItemId}, usuário {UserId}",
            message.Type, message.OutboxItemId, message.UserId ?? "-");

        return Task.FromResult(EmailSendResult.Sent());
    }
}
