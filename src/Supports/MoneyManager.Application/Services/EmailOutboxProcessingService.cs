using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;

namespace MoneyManager.Application.Services;

/// <summary>
/// Processamento da fila de e-mails pelo Worker: devolve itens presos, reserva os itens vencidos um
/// a um (claim atômico), monta o e-mail com o template gravado em <c>email_templates</c> (ou o padrão
/// do código, se não houver) e envia pelo <see cref="IEmailSender"/>, com os cabeçalhos extras do item.
/// Erro temporário agenda nova tentativa com espera crescente até <see cref="EmailOutboxProcessingSettings.MaxAttempts"/>;
/// recusa definitiva do provedor encerra o item na hora. Logs e passos do processo levam só tipo,
/// ID do item e ID do usuário — nunca endereço, token ou conteúdo.
/// </summary>
public interface IEmailOutboxProcessingService
{
    /// <summary>Indica se há trabalho (item vencido na fila ou preso em envio).</summary>
    Task<bool> HasPendingWorkAsync(DateTime nowUtc, EmailOutboxProcessingSettings settings);

    Task<EmailOutboxProcessingSummary> ProcessPendingAsync(
        DateTime nowUtc,
        EmailOutboxProcessingSettings settings,
        CancellationToken cancellationToken);
}

/// <summary>Parâmetros do processamento (vindos das opções do Worker).</summary>
public sealed record EmailOutboxProcessingSettings
{
    /// <summary>Tentativas de envio antes da falha definitiva em erros temporários.</summary>
    public int MaxAttempts { get; init; } = 5;

    /// <summary>Item em envio há mais tempo que isto é considerado preso e volta para a fila.</summary>
    public TimeSpan StuckAfter { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Máximo de itens enviados por ciclo do Worker.</summary>
    public int MaxItemsPerCycle { get; init; } = 20;

    /// <summary>
    /// Espera antes de cada nova tentativa, pela ordem (1ª, 2ª, …); depois da última, repete a maior.
    /// </summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; init; } = DefaultRetryDelays;

    public static IReadOnlyList<TimeSpan> DefaultRetryDelays { get; } =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(60),
    ];

    /// <summary>Espera da nova tentativa depois de <paramref name="attempts"/> tentativas feitas.</summary>
    public TimeSpan GetRetryDelay(int attempts)
    {
        if (RetryDelays.Count == 0)
            return TimeSpan.FromMinutes(1);

        var index = Math.Clamp(attempts - 1, 0, RetryDelays.Count - 1);
        return RetryDelays[index];
    }
}

public sealed record EmailOutboxProcessingSummary(
    long Recovered,
    long FailedStuck,
    int Sent,
    int Retried,
    int Failed);

public class EmailOutboxProcessingService : IEmailOutboxProcessingService
{
    public const string StuckTooManyAttemptsReason = "Envio interrompido várias vezes (item preso)";
    public const string MissingRecipientReason = "Item sem destinatário";
    public const string UnexpectedErrorReason = "Erro inesperado no envio";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailSender _emailSender;
    private readonly IProcessLogger _processLogger;

    public EmailOutboxProcessingService(
        IUnitOfWork unitOfWork,
        IEmailSender emailSender,
        IProcessLogger processLogger)
    {
        _unitOfWork = unitOfWork;
        _emailSender = emailSender;
        _processLogger = processLogger;
    }

    public async Task<bool> HasPendingWorkAsync(DateTime nowUtc, EmailOutboxProcessingSettings settings)
    {
        if (await _unitOfWork.EmailOutbox.AnyDueAsync(nowUtc))
            return true;

        return await _unitOfWork.EmailOutbox.AnyStuckAsync(nowUtc - settings.StuckAfter);
    }

    public async Task<EmailOutboxProcessingSummary> ProcessPendingAsync(
        DateTime nowUtc,
        EmailOutboxProcessingSettings settings,
        CancellationToken cancellationToken)
    {
        var released = await _unitOfWork.EmailOutbox.ReleaseStuckAsync(
            nowUtc - settings.StuckAfter, settings.MaxAttempts, StuckTooManyAttemptsReason, nowUtc);

        if (released.Requeued > 0 || released.Failed > 0)
        {
            _processLogger.AddWarning("E-mails presos em envio liberados", new Dictionary<string, object?>
            {
                ["requeued"] = released.Requeued,
                ["failed"] = released.Failed,
            });
        }

        int sent = 0, retried = 0, failed = 0;

        for (var i = 0; i < settings.MaxItemsPerCycle && !cancellationToken.IsCancellationRequested; i++)
        {
            var item = await _unitOfWork.EmailOutbox.ClaimNextDueAsync(nowUtc);
            if (item is null)
                break;

            switch (await ProcessItemAsync(item, nowUtc, settings, cancellationToken))
            {
                case ItemOutcome.Sent: sent++; break;
                case ItemOutcome.Retried: retried++; break;
                case ItemOutcome.Failed: failed++; break;
            }
        }

        var summary = new EmailOutboxProcessingSummary(released.Requeued, released.Failed, sent, retried, failed);
        _processLogger.AddStep("Fila de e-mails processada", new Dictionary<string, object?>
        {
            ["recovered"] = summary.Recovered,
            ["failedStuck"] = summary.FailedStuck,
            ["sent"] = summary.Sent,
            ["retried"] = summary.Retried,
            ["failed"] = summary.Failed,
        });

        return summary;
    }

    private enum ItemOutcome { Sent, Retried, Failed }

    private async Task<ItemOutcome> ProcessItemAsync(
        EmailOutboxItem item,
        DateTime nowUtc,
        EmailOutboxProcessingSettings settings,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.ToEmail))
            return await FailAsync(item, MissingRecipientReason, nowUtc);

        EmailSendResult result;
        try
        {
            // Template atual do banco (editado no Backoffice), com o padrão do código como reserva
            var stored = await _unitOfWork.EmailTemplates.GetAsync(item.Type);
            var rendered = EmailRenderer.Render(EmailTemplateCatalog.ContentOrDefault(item.Type, stored), item.Placeholders);
            result = await _emailSender.SendAsync(
                new EmailMessage(item.Id, item.UserId, item.Type, item.ToEmail, rendered.Subject, rendered.Html, rendered.Text, item.Headers),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Desligamento do host: o item volta para a fila sem contar a tentativa
            await _unitOfWork.EmailOutbox.ReturnToQueueAsync(item.Id, nowUtc);
            throw;
        }
        catch (Exception ex)
        {
            // A exceção pode citar o destinatário: registra só o tipo dela
            _processLogger.AddWarning("Erro inesperado ao enviar e-mail", ItemData(item, ex.GetType().Name));
            result = EmailSendResult.Transient(UnexpectedErrorReason);
        }

        switch (result.Status)
        {
            case EmailSendStatus.Sent:
                await _unitOfWork.EmailOutbox.MarkSentAsync(item.Id, nowUtc);
                _processLogger.AddStep("E-mail enviado", ItemData(item));
                return ItemOutcome.Sent;

            case EmailSendStatus.PermanentFailure:
                return await FailAsync(item, result.Reason ?? "Recusa definitiva do provedor", nowUtc);

            default:
                var reason = result.Reason ?? "Falha temporária no envio";
                if (item.Attempts >= settings.MaxAttempts)
                    return await FailAsync(item, reason, nowUtc);

                var nextAttemptAt = nowUtc + settings.GetRetryDelay(item.Attempts);
                await _unitOfWork.EmailOutbox.ScheduleRetryAsync(item.Id, nextAttemptAt, reason, nowUtc);
                _processLogger.AddWarning("Envio de e-mail será tentado de novo", ItemData(item, reason, nextAttemptAt));
                return ItemOutcome.Retried;
        }
    }

    private async Task<ItemOutcome> FailAsync(EmailOutboxItem item, string reason, DateTime nowUtc)
    {
        await _unitOfWork.EmailOutbox.MarkFailedAsync(item.Id, reason, nowUtc);
        _processLogger.AddWarning("Envio de e-mail falhou definitivamente", ItemData(item, reason));
        return ItemOutcome.Failed;
    }

    private static Dictionary<string, object?> ItemData(EmailOutboxItem item, string? reason = null, DateTime? nextAttemptAt = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["outboxItemId"] = item.Id,
            ["userId"] = item.UserId,
            ["type"] = item.Type.ToString(),
            ["attempts"] = item.Attempts,
        };
        if (reason is not null)
            data["reason"] = reason;
        if (nextAttemptAt is not null)
            data["nextAttemptAt"] = nextAttemptAt.Value.ToString("O");
        return data;
    }
}
