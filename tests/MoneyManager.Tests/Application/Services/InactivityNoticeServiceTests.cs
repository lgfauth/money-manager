using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InactivityNoticeServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string OtherUserId = "6650a1b2c3d4e5f6a7b8c9d1";
    private const string Email = "ana@exemplo.com";
    private const string RawToken = "token-claro-de-desativacao";
    private const string WebBaseUrl = "https://moneymanager.com.br";
    private const string ApiBaseUrl = "https://api.moneymanager.com.br";

    // 13h UTC = 10h de Brasília, horário padrão do job
    private static readonly DateTime Now = new(2026, 12, 7, 13, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime OldestPresence = Now.AddDays(-400);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserPresenceRepository _presences = Substitute.For<IUserPresenceRepository>();
    private readonly IUserInactivityNoticeRepository _notices = Substitute.For<IUserInactivityNoticeRepository>();
    private readonly IUserTokenService _tokens = Substitute.For<IUserTokenService>();
    private readonly IEmailOutboxService _outbox = Substitute.For<IEmailOutboxService>();
    private readonly ListLogger<InactivityNoticeService> _logger = new();
    private readonly InactivityNoticeService _service;

    public InactivityNoticeServiceTests()
    {
        _unitOfWork.UserPresences.Returns(_presences);
        _unitOfWork.UserInactivityNotices.Returns(_notices);
        _presences.GetOldestPresenceCreatedAtAsync().Returns(OldestPresence);
        _notices.TryReserveReminderAsync(default!, default, default).ReturnsForAnyArgs(true);
        _notices.TryReserveFinalNoticeAsync(default!, default, default, default).ReturnsForAnyArgs(true);
        _tokens.IssueReusableAsync(default!, default, default!, default).ReturnsForAnyArgs(RawToken);

        _service = new InactivityNoticeService(
            _unitOfWork,
            _tokens,
            _outbox,
            new EmailOptions { WebBaseUrl = WebBaseUrl, ApiBaseUrl = ApiBaseUrl },
            _logger);
    }

    // --- Consulta ---

    [Fact]
    public async Task ProcessAsync_ShouldQueryWithPolicyLimitsAndOldestPresenceAsFallback()
    {
        // Arrange
        GivenCandidates();

        // Act
        await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.Received(1).GetCandidatesAsync(Arg.Is<InactivityNoticeCandidateQuery>(q =>
            q.ReminderReferenceAtOrBeforeUtc == Now.AddDays(-45)
            && q.FinalNoticeReferenceAtOrBeforeUtc == Now.AddDays(-60)
            && q.ReminderSentAtOrBeforeUtc == Now.AddDays(-7)
            && q.FallbackReferenceUtc == OldestPresence
            && q.Limit == 50));
    }

    [Fact]
    public async Task ProcessAsync_WithoutAnyPresence_ShouldQueryWithoutFallback()
    {
        // Arrange — sem nenhuma presença na base, quem não tem registro não é candidato
        _presences.GetOldestPresenceCreatedAtAsync().Returns((DateTime?)null);
        GivenCandidates();

        // Act
        await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.Received(1).GetCandidatesAsync(Arg.Is<InactivityNoticeCandidateQuery>(q => q.FallbackReferenceUtc == null));
    }

    [Fact]
    public async Task ProcessAsync_WithInvalidSettings_ShouldThrowWithoutQuerying()
    {
        // Act + Assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.ProcessAsync(new InactivityNoticeSettings { MaxEmailsPerRun = 0 }, Now));
        await _notices.DidNotReceiveWithAnyArgs().GetCandidatesAsync(default!);
    }

    // --- Lembrete ---

    [Fact]
    public async Task ProcessAsync_ReminderCandidate_ShouldReserveIssueTokenAndQueueWithUnsubscribeHeaders()
    {
        // Arrange
        var reference = Now.AddDays(-45.5);
        GivenCandidates(Candidate(UserId, reference));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert — reserva com a referência do ciclo, antes do token e da fila
        Received.InOrder(() =>
        {
            _notices.TryReserveReminderAsync(UserId, reference, Now);
            _tokens.IssueReusableAsync(UserId, UserTokenPurpose.InactivityReminderOptOut, Email, TimeSpan.FromDays(90));
            _outbox.EnqueueAsync(EmailType.InactivityReminder, UserId, Email,
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<IReadOnlyDictionary<string, string>?>());
        });

        var call = _outbox.ReceivedCalls().Single();
        var placeholders = (IReadOnlyDictionary<string, string>)call.GetArguments()[3]!;
        var headers = (IReadOnlyDictionary<string, string>)call.GetArguments()[4]!;
        Assert.Equal("Ana", placeholders[EmailTemplateCatalog.Name]);
        Assert.Equal($"{WebBaseUrl}/login", placeholders[EmailTemplateCatalog.Link]);
        Assert.Equal("45", placeholders[EmailTemplateCatalog.DaysWithoutAccess]);
        Assert.Equal($"{WebBaseUrl}/email-preferences/opt-out?token={RawToken}", placeholders[EmailTemplateCatalog.UnsubscribeLink]);
        Assert.Equal($"<{ApiBaseUrl}/api/email-preferences/inactivity-reminders/one-click?token={RawToken}>", headers["List-Unsubscribe"]);
        Assert.Equal("List-Unsubscribe=One-Click", headers["List-Unsubscribe-Post"]);

        Assert.Equal(new InactivityNoticeRunResult(1, 0, 0, 0), result);
    }

    [Fact]
    public async Task ProcessAsync_ReminderAlreadyReserved_ShouldNotIssueTokenNorQueue()
    {
        // Arrange — outra execução reservou primeiro (processar duas vezes no mesmo instante)
        GivenCandidates(Candidate(UserId, Now.AddDays(-50)));
        _notices.TryReserveReminderAsync(UserId, Arg.Any<DateTime>(), Now).Returns(false);

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _tokens.DidNotReceiveWithAnyArgs().IssueReusableAsync(default!, default, default!, default);
        Assert.Empty(_outbox.ReceivedCalls());
        Assert.Equal(new InactivityNoticeRunResult(0, 0, 0, 0), result);
    }

    [Fact]
    public async Task ProcessAsync_ReminderQueueFailure_ShouldReleaseReservationAndCountFailure()
    {
        // Arrange
        GivenCandidates(Candidate(UserId, Now.AddDays(-50)));
        _outbox.EnqueueAsync(default, default, default!, default!, default)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("fila indisponível"));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.Received(1).ReleaseReminderAsync(UserId, Now);
        Assert.Equal(new InactivityNoticeRunResult(0, 0, 0, 1), result);
    }

    [Fact]
    public async Task ProcessAsync_TokenFailure_ShouldReleaseReservationWithoutQueueing()
    {
        // Arrange
        GivenCandidates(Candidate(UserId, Now.AddDays(-50)));
        _tokens.IssueReusableAsync(default!, default, default!, default)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("banco indisponível"));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.Received(1).ReleaseReminderAsync(UserId, Now);
        Assert.Empty(_outbox.ReceivedCalls());
        Assert.Equal(1, result.Failures);
    }

    [Fact]
    public async Task ProcessAsync_ReleaseFailure_ShouldLogAndContinueWithNextCandidate()
    {
        // Arrange
        GivenCandidates(Candidate(UserId, Now.AddDays(-50)), Candidate(OtherUserId, Now.AddDays(-50)));
        _outbox.EnqueueAsync(Arg.Any<EmailType>(), UserId, Arg.Any<string>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<IReadOnlyDictionary<string, string>?>())
            .ThrowsAsync(new InvalidOperationException("fila indisponível"));
        _notices.ReleaseReminderAsync(UserId, Now).ThrowsAsync(new InvalidOperationException("banco indisponível"));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        Assert.Equal(new InactivityNoticeRunResult(1, 0, 0, 1), result);
        Assert.Contains(_logger.Entries, e => e.Contains("Falha ao desfazer a reserva") && e.Contains(UserId));
    }

    // --- Aviso final ---

    [Fact]
    public async Task ProcessAsync_FinalNoticeCandidate_ShouldReserveWithDeletionDateAndQueueSameDate()
    {
        // Arrange — lembrete do ciclo há 8 dias e 62 dias sem acesso
        var reference = Now.AddDays(-62);
        var notice = new UserInactivityNotice { UserId = UserId, CycleAccessAt = reference, ReminderSentAt = Now.AddDays(-8) };
        GivenCandidates(Candidate(UserId, reference, notice: notice));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert — a data gravada é a do aviso + 15 dias, a mesma do e-mail
        await _notices.Received(1).TryReserveFinalNoticeAsync(UserId, reference, Now, Now.AddDays(15));
        await _tokens.DidNotReceiveWithAnyArgs().IssueReusableAsync(default!, default, default!, default);

        var call = _outbox.ReceivedCalls().Single();
        Assert.Equal(EmailType.InactivityFinalNotice, call.GetArguments()[0]);
        var placeholders = (IReadOnlyDictionary<string, string>)call.GetArguments()[3]!;
        Assert.Equal("62", placeholders[EmailTemplateCatalog.DaysWithoutAccess]);
        Assert.Equal("22/12/2026", placeholders[EmailTemplateCatalog.DeletionDate]);
        Assert.Equal($"{WebBaseUrl}/login", placeholders[EmailTemplateCatalog.Link]);
        Assert.False(placeholders.ContainsKey(EmailTemplateCatalog.UnsubscribeLink));
        // Sobrecarga sem cabeçalhos: o aviso final não tem descadastro
        Assert.Equal(4, call.GetArguments().Length);

        Assert.Equal(new InactivityNoticeRunResult(0, 1, 0, 0), result);
    }

    [Fact]
    public async Task ProcessAsync_FinalNoticeWithRemindersDisabled_ShouldSendDirectly()
    {
        // Arrange
        GivenCandidates(Candidate(UserId, Now.AddDays(-60), remindersDisabled: true));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.DidNotReceiveWithAnyArgs().TryReserveReminderAsync(default!, default, default);
        Assert.Equal(1, result.FinalNoticesQueued);
    }

    [Fact]
    public async Task ProcessAsync_FinalNoticeQueueFailure_ShouldReleaseReservation()
    {
        // Arrange
        GivenCandidates(Candidate(UserId, Now.AddDays(-60), remindersDisabled: true));
        _outbox.EnqueueAsync(default, default, default!, default!)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("fila indisponível"));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.Received(1).ReleaseFinalNoticeAsync(UserId, Now);
        Assert.Equal(new InactivityNoticeRunResult(0, 0, 0, 1), result);
    }

    [Fact]
    public async Task ProcessAsync_FinalNoticeAlreadyReserved_ShouldNotQueue()
    {
        // Arrange
        GivenCandidates(Candidate(UserId, Now.AddDays(-60), remindersDisabled: true));
        _notices.TryReserveFinalNoticeAsync(UserId, Arg.Any<DateTime>(), Now, Arg.Any<DateTime>()).Returns(false);

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        Assert.Empty(_outbox.ReceivedCalls());
        Assert.Equal(new InactivityNoticeRunResult(0, 0, 0, 0), result);
    }

    // --- Limite, contagens e regra ---

    [Fact]
    public async Task ProcessAsync_WithMoreDueThanLimit_ShouldReportPendingForNextRun()
    {
        // Arrange — 2 devolvidos (o limite) de 5 devidos
        GivenCandidatesWithTotal(5,
            Candidate(UserId, Now.AddDays(-60), remindersDisabled: true),
            Candidate(OtherUserId, Now.AddDays(-50)));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings { MaxEmailsPerRun = 2 }, Now);

        // Assert
        await _notices.Received(1).GetCandidatesAsync(Arg.Is<InactivityNoticeCandidateQuery>(q => q.Limit == 2));
        Assert.Equal(new InactivityNoticeRunResult(1, 1, 3, 0), result);
    }

    [Fact]
    public async Task ProcessAsync_ShouldNeverQueueMoreThanTheLimit()
    {
        // Arrange — repositório devolvendo mais que o pedido
        GivenCandidatesWithTotal(3,
            Candidate(UserId, Now.AddDays(-50)),
            Candidate(OtherUserId, Now.AddDays(-50)),
            Candidate("6650a1b2c3d4e5f6a7b8c9d2", Now.AddDays(-50)));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings { MaxEmailsPerRun = 2 }, Now);

        // Assert
        Assert.Equal(2, _outbox.ReceivedCalls().Count());
        Assert.Equal(2, result.RemindersQueued);
    }

    [Fact]
    public async Task ProcessAsync_CandidateThePolicyRejects_ShouldBeSkipped()
    {
        // Arrange — devolvido pela consulta, mas com lembrete no ciclo há 2 dias (a regra confirma o tipo)
        var reference = Now.AddDays(-70);
        var notice = new UserInactivityNotice { UserId = UserId, CycleAccessAt = reference, ReminderSentAt = Now.AddDays(-2) };
        GivenCandidates(Candidate(UserId, reference, notice: notice));

        // Act
        var result = await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        await _notices.DidNotReceiveWithAnyArgs().TryReserveReminderAsync(default!, default, default);
        await _notices.DidNotReceiveWithAnyArgs().TryReserveFinalNoticeAsync(default!, default, default, default);
        Assert.Equal(new InactivityNoticeRunResult(0, 0, 0, 0), result);
    }

    [Fact]
    public async Task ProcessAsync_ShouldNotLogEmailOrToken()
    {
        // Arrange — um envio, uma reserva perdida e uma falha
        GivenCandidates(
            Candidate(UserId, Now.AddDays(-50)),
            Candidate(OtherUserId, Now.AddDays(-60), remindersDisabled: true),
            Candidate("6650a1b2c3d4e5f6a7b8c9d2", Now.AddDays(-50)));
        _notices.TryReserveFinalNoticeAsync(OtherUserId, Arg.Any<DateTime>(), Now, Arg.Any<DateTime>()).Returns(false);
        _outbox.EnqueueAsync(Arg.Any<EmailType>(), "6650a1b2c3d4e5f6a7b8c9d2", Arg.Any<string>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<IReadOnlyDictionary<string, string>?>())
            .ThrowsAsync(new InvalidOperationException($"falha com {Email} e {RawToken}"));

        // Act
        await _service.ProcessAsync(new InactivityNoticeSettings(), Now);

        // Assert
        Assert.NotEmpty(_logger.Entries);
        Assert.DoesNotContain(_logger.Entries, e => e.Contains(Email) || e.Contains(RawToken));
    }

    [Fact]
    public void FormatDeletionDate_ShouldUseBrasiliaDate()
    {
        // 02h UTC do dia 23 ainda é dia 22 em Brasília
        Assert.Equal("22/12/2026", InactivityNoticeService.FormatDeletionDate(new DateTime(2026, 12, 23, 2, 0, 0, DateTimeKind.Utc)));
    }

    private void GivenCandidates(params InactivityNoticeCandidate[] candidates)
        => GivenCandidatesWithTotal(candidates.Length, candidates);

    private void GivenCandidatesWithTotal(long totalDue, params InactivityNoticeCandidate[] candidates)
        => _notices.GetCandidatesAsync(Arg.Any<InactivityNoticeCandidateQuery>())
            .Returns(new InactivityNoticeCandidatePage { Items = candidates, TotalDue = totalDue });

    private static InactivityNoticeCandidate Candidate(
        string userId, DateTime reference, bool remindersDisabled = false, UserInactivityNotice? notice = null)
        => new()
        {
            UserId = userId,
            Name = "Ana",
            Email = Email,
            ReferenceUtc = reference,
            RemindersDisabled = remindersDisabled,
            Notice = notice,
        };

    /// <summary>Logger que guarda todas as mensagens formatadas.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }
}
