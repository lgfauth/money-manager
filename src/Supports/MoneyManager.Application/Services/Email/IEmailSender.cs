using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Services.Email;

/// <summary>
/// Provedor de envio de e-mail (Resend ou Log, escolhido por <c>Email:Provider</c>). Só o Worker
/// envia; a API grava na fila. Implementações nunca registram em log o endereço, o assunto nem o
/// conteúdo — só o tipo, o ID do item da fila e o ID do usuário.
/// </summary>
public interface IEmailSender
{
    /// <summary>Envia o e-mail e devolve o resultado; erros do provedor não viram exceção.</summary>
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// E-mail já montado, com os IDs usados nos logs. <see cref="Headers"/> são cabeçalhos extras (ex.:
/// <c>List-Unsubscribe</c>), que podem conter link com token: só os nomes podem ir para log.
/// </summary>
public sealed record EmailMessage(
    string OutboxItemId,
    string? UserId,
    EmailType Type,
    string To,
    string Subject,
    string Html,
    string Text,
    IReadOnlyDictionary<string, string>? Headers = null);

/// <summary>Resultado do envio.</summary>
public enum EmailSendStatus
{
    Sent,

    /// <summary>Erro que pode passar sozinho (rede, tempo esgotado, 429, 5xx): tentar de novo.</summary>
    TransientFailure,

    /// <summary>Recusa definitiva do provedor (4xx exceto 429): não adianta tentar de novo.</summary>
    PermanentFailure
}

/// <summary>Resultado do envio; <see cref="Reason"/> nunca contém dados pessoais.</summary>
public sealed record EmailSendResult(EmailSendStatus Status, string? Reason = null)
{
    public static EmailSendResult Sent() => new(EmailSendStatus.Sent);
    public static EmailSendResult Transient(string reason) => new(EmailSendStatus.TransientFailure, reason);
    public static EmailSendResult Permanent(string reason) => new(EmailSendStatus.PermanentFailure, reason);
}
