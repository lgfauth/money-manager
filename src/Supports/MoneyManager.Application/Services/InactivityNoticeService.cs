using System.Globalization;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>Contagens de uma execução dos avisos de ausência.</summary>
/// <param name="RemindersQueued">Lembretes enfileirados.</param>
/// <param name="FinalNoticesQueued">Avisos finais enfileirados.</param>
/// <param name="PendingForNextRun">Avisos devidos que passaram do limite da execução.</param>
/// <param name="Failures">Avisos reservados que não entraram na fila (a reserva foi desfeita).</param>
public sealed record InactivityNoticeRunResult(
    int RemindersQueued,
    int FinalNoticesQueued,
    long PendingForNextRun,
    int Failures);

public interface IInactivityNoticeService
{
    /// <summary>
    /// Enfileira os avisos de ausência devidos em <paramref name="nowUtc"/>, até
    /// <see cref="InactivityNoticeSettings.MaxEmailsPerRun"/> (avisos finais primeiro). Cada envio é
    /// reservado no controle antes de entrar na fila, então repetir a execução não duplica. Lança
    /// <see cref="ArgumentException"/> se as configurações forem inválidas.
    /// </summary>
    Task<InactivityNoticeRunResult> ProcessAsync(
        InactivityNoticeSettings settings, DateTime nowUtc, CancellationToken cancellationToken = default);
}

/// <summary>
/// Avisos de ausência para usuários inativos (especificação 014): busca os candidatos, confirma o
/// tipo pela <see cref="InactivityNoticePolicy"/>, reserva o envio em <c>user_inactivity_notices</c>
/// e enfileira o e-mail em <c>email_outbox</c>. Sem transação (o MongoDB pode não ser réplica): a
/// reserva vem antes da fila e é desfeita se o enfileiramento falhar. Logs só com o ID do usuário,
/// nunca com e-mail ou token.
/// </summary>
public class InactivityNoticeService : IInactivityNoticeService
{
    /// <summary>Página do Web aberta pelo botão dos e-mails (login, com acesso ao "Esqueci minha senha").</summary>
    public const string LoginPath = "/login";

    /// <summary>Formato de <c>{{dataExclusao}}</c>, no horário de Brasília.</summary>
    public const string DeletionDateFormat = "dd/MM/yyyy";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserTokenService _userTokenService;
    private readonly IEmailOutboxService _emailOutboxService;
    private readonly EmailOptions _emailOptions;
    private readonly ILogger<InactivityNoticeService> _logger;

    public InactivityNoticeService(
        IUnitOfWork unitOfWork,
        IUserTokenService userTokenService,
        IEmailOutboxService emailOutboxService,
        EmailOptions emailOptions,
        ILogger<InactivityNoticeService> logger)
    {
        _unitOfWork = unitOfWork;
        _userTokenService = userTokenService;
        _emailOutboxService = emailOutboxService;
        _emailOptions = emailOptions;
        _logger = logger;
    }

    public async Task<InactivityNoticeRunResult> ProcessAsync(
        InactivityNoticeSettings settings, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.GetValidationErrors();
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(settings));

        var fallbackReference = await _unitOfWork.UserPresences.GetOldestPresenceCreatedAtAsync();
        var query = InactivityNoticePolicy.BuildQuery(settings, nowUtc, fallbackReference);
        var page = await _unitOfWork.UserInactivityNotices.GetCandidatesAsync(query);

        int reminders = 0, finalNotices = 0, failures = 0;
        foreach (var candidate in page.Items.Take(settings.MaxEmailsPerRun))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var kind = InactivityNoticePolicy.Decide(
                candidate.ReferenceUtc, candidate.Notice, candidate.RemindersDisabled, settings, nowUtc);

            var outcome = kind switch
            {
                InactivityNoticeKind.Reminder => await SendReminderAsync(candidate, nowUtc),
                InactivityNoticeKind.FinalNotice => await SendFinalNoticeAsync(candidate, settings, nowUtc),
                _ => SendOutcome.Skipped,
            };

            switch (outcome)
            {
                case SendOutcome.Queued when kind == InactivityNoticeKind.Reminder:
                    reminders++;
                    break;
                case SendOutcome.Queued:
                    finalNotices++;
                    break;
                case SendOutcome.Failed:
                    failures++;
                    break;
            }
        }

        var pending = Math.Max(0, page.TotalDue - page.Items.Count);

        _logger.LogInformation(
            "Avisos de ausência: {Reminders} lembretes e {FinalNotices} avisos finais enfileirados, {Pending} para a próxima execução e {Failures} falhas",
            reminders, finalNotices, pending, failures);

        return new InactivityNoticeRunResult(reminders, finalNotices, pending, failures);
    }

    private async Task<SendOutcome> SendReminderAsync(InactivityNoticeCandidate candidate, DateTime nowUtc)
    {
        if (!await _unitOfWork.UserInactivityNotices.TryReserveReminderAsync(candidate.UserId, candidate.ReferenceUtc, nowUtc))
            return LostReservation(candidate, InactivityNoticeKind.Reminder);

        try
        {
            // Token só depois da reserva: quem perde a corrida não deixa link emitido à toa
            var rawToken = await _userTokenService.IssueReusableAsync(
                candidate.UserId,
                UserTokenPurpose.InactivityReminderOptOut,
                candidate.Email,
                InactivityReminderOptOutService.TokenValidity);

            await _emailOutboxService.EnqueueAsync(
                EmailType.InactivityReminder,
                candidate.UserId,
                candidate.Email,
                new Dictionary<string, string>
                {
                    [EmailTemplateCatalog.Name] = candidate.Name,
                    [EmailTemplateCatalog.Link] = BuildLoginLink(),
                    [EmailTemplateCatalog.DaysWithoutAccess] = DaysWithoutAccessText(candidate, nowUtc),
                    [EmailTemplateCatalog.UnsubscribeLink] = InactivityReminderOptOutService.BuildOptOutPageLink(_emailOptions.WebBaseUrl, rawToken),
                },
                InactivityReminderOptOutService.BuildUnsubscribeHeaders(_emailOptions.ApiBaseUrl, rawToken));

            return SendOutcome.Queued;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Falha ao enfileirar o lembrete de ausência do usuário {UserId}: {ErrorType}",
                candidate.UserId, ex.GetType().Name);
            await ReleaseAsync(candidate.UserId, InactivityNoticeKind.Reminder,
                () => _unitOfWork.UserInactivityNotices.ReleaseReminderAsync(candidate.UserId, nowUtc));
            return SendOutcome.Failed;
        }
    }

    private async Task<SendOutcome> SendFinalNoticeAsync(
        InactivityNoticeCandidate candidate, InactivityNoticeSettings settings, DateTime nowUtc)
    {
        // A mesma data vai para o controle e para o e-mail
        var deletionEligibleAt = InactivityNoticePolicy.GetDeletionEligibleAt(settings, nowUtc);

        if (!await _unitOfWork.UserInactivityNotices.TryReserveFinalNoticeAsync(
                candidate.UserId, candidate.ReferenceUtc, nowUtc, deletionEligibleAt))
            return LostReservation(candidate, InactivityNoticeKind.FinalNotice);

        try
        {
            await _emailOutboxService.EnqueueAsync(
                EmailType.InactivityFinalNotice,
                candidate.UserId,
                candidate.Email,
                new Dictionary<string, string>
                {
                    [EmailTemplateCatalog.Name] = candidate.Name,
                    [EmailTemplateCatalog.Link] = BuildLoginLink(),
                    [EmailTemplateCatalog.DaysWithoutAccess] = DaysWithoutAccessText(candidate, nowUtc),
                    [EmailTemplateCatalog.DeletionDate] = FormatDeletionDate(deletionEligibleAt),
                });

            return SendOutcome.Queued;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Falha ao enfileirar o aviso final de ausência do usuário {UserId}: {ErrorType}",
                candidate.UserId, ex.GetType().Name);
            await ReleaseAsync(candidate.UserId, InactivityNoticeKind.FinalNotice,
                () => _unitOfWork.UserInactivityNotices.ReleaseFinalNoticeAsync(candidate.UserId, nowUtc));
            return SendOutcome.Failed;
        }
    }

    /// <summary>Data de <c>{{dataExclusao}}</c>: o dia de Brasília do instante gravado no controle.</summary>
    public static string FormatDeletionDate(DateTime deletionEligibleAtUtc)
        => AssistantCalendar.ToBrazilTime(deletionEligibleAtUtc).ToString(DeletionDateFormat, CultureInfo.InvariantCulture);

    private string BuildLoginLink() => $"{_emailOptions.WebBaseUrl.TrimEnd('/')}{LoginPath}";

    private static string DaysWithoutAccessText(InactivityNoticeCandidate candidate, DateTime nowUtc)
        => InactivityNoticePolicy.GetDaysWithoutAccess(candidate.ReferenceUtc, nowUtc).ToString(CultureInfo.InvariantCulture);

    private SendOutcome LostReservation(InactivityNoticeCandidate candidate, InactivityNoticeKind kind)
    {
        // Outra execução reservou o mesmo aviso antes: nada é enfileirado
        _logger.LogInformation(
            "Aviso de ausência {Kind} do usuário {UserId} já reservado por outra execução",
            kind, candidate.UserId);
        return SendOutcome.Skipped;
    }

    private async Task ReleaseAsync(string userId, InactivityNoticeKind kind, Func<Task> release)
    {
        try
        {
            await release();
        }
        catch (Exception ex)
        {
            // Sem desfazer, o aviso deste ciclo não sai: precisa de correção manual no controle
            _logger.LogError(
                "Falha ao desfazer a reserva do aviso de ausência {Kind} do usuário {UserId}: {ErrorType}",
                kind, userId, ex.GetType().Name);
        }
    }

    private enum SendOutcome
    {
        Queued,
        Skipped,
        Failed,
    }
}
