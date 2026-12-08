using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class EmailOutboxProcessingServiceTests
{
    private const string UserId = "user-1";
    private const string Recipient = "maria.sigilosa@exemplo.com";
    private const string Token = "token-sigiloso-123";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);
    private static readonly EmailOutboxProcessingSettings Settings = new();

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IEmailOutboxRepository _outbox = Substitute.For<IEmailOutboxRepository>();
    private readonly IEmailSender _sender = Substitute.For<IEmailSender>();
    private readonly IProcessLogger _processLogger = Substitute.For<IProcessLogger>();
    private readonly EmailOutboxProcessingService _service;

    public EmailOutboxProcessingServiceTests()
    {
        _unitOfWork.EmailOutbox.Returns(_outbox);
        // Sem template no banco: vale o padrão do código
        var templates = Substitute.For<IEmailTemplateRepository>();
        templates.GetAsync(Arg.Any<EmailType>()).Returns((EmailTemplate?)null);
        _unitOfWork.EmailTemplates.Returns(templates);
        _outbox.ReleaseStuckAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(new EmailOutboxStuckRelease(0, 0));
        _outbox.ClaimNextDueAsync(Arg.Any<DateTime>()).Returns((EmailOutboxItem?)null);
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent());
        _service = new EmailOutboxProcessingService(_unitOfWork, _sender, _processLogger);
    }

    private static EmailOutboxItem Item(int attempts = 1, string name = "Maria") => new()
    {
        UserId = UserId,
        ToEmail = Recipient,
        Type = EmailType.EmailConfirmation,
        Status = EmailOutboxStatus.Sending,
        Attempts = attempts,
        SendingStartedAt = Now,
        Placeholders = new Dictionary<string, string>
        {
            ["nome"] = name,
            ["link"] = $"https://moneymanager.com.br/confirm-email?token={Token}",
            ["validade"] = "7 dias",
            ["email"] = Recipient,
        },
    };

    private EmailOutboxItem Claim(EmailOutboxItem item)
    {
        _outbox.ClaimNextDueAsync(Now).Returns(item, (EmailOutboxItem?)null);
        return item;
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenSent_ShouldRenderDefaultTemplateAndMarkSent()
    {
        // Arrange
        var item = Claim(Item());
        EmailMessage? message = null;
        _sender.SendAsync(Arg.Do<EmailMessage>(m => message = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Sent);
        await _outbox.Received(1).MarkSentAsync(item.Id, Now);
        Assert.NotNull(message);
        Assert.Equal(item.Id, message!.OutboxItemId);
        Assert.Equal(UserId, message.UserId);
        Assert.Equal(Recipient, message.To);
        Assert.Equal("Confirme seu e-mail no MoneyManager", message.Subject);
        Assert.Contains($"href=\"https://moneymanager.com.br/confirm-email?token={Token}\"", message.Html);
        Assert.Contains(Token, message.Text);
        Assert.Null(message.Headers);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithHeaders_ShouldSendThemAndRenderTheReminder()
    {
        // Arrange — a fila guarda os nomes dos placeholders em minúsculas
        var headers = new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<https://api.moneymanager.com.br/api/email-preferences/inactivity-reminders/one-click?token={Token}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        };
        var item = Claim(new EmailOutboxItem
        {
            UserId = UserId,
            ToEmail = Recipient,
            Type = EmailType.InactivityReminder,
            Status = EmailOutboxStatus.Sending,
            Attempts = 1,
            SendingStartedAt = Now,
            Placeholders = new Dictionary<string, string>
            {
                ["nome"] = "Maria",
                ["link"] = "https://moneymanager.com.br/login",
                ["diassemacesso"] = "45",
                ["linkdescadastro"] = $"https://moneymanager.com.br/email-preferences/opt-out?token={Token}",
            },
            Headers = headers,
        });
        EmailMessage? message = null;
        _sender.SendAsync(Arg.Do<EmailMessage>(m => message = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Sent);
        await _outbox.Received(1).MarkSentAsync(item.Id, Now);
        Assert.NotNull(message);
        Assert.Equal(headers, message!.Headers);
        Assert.Equal(EmailType.InactivityReminder, message.Type);
        Assert.Contains("Faz 45 dias", message.Html);
        Assert.Contains($"href=\"https://moneymanager.com.br/email-preferences/opt-out?token={Token}\"", message.Html);
        Assert.Contains($"https://moneymanager.com.br/email-preferences/opt-out?token={Token}", message.Text);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithStoredTemplate_ShouldRenderTheEditedTemplate()
    {
        // Arrange — template editado no Backoffice tem prioridade sobre o padrão do código
        var templates = Substitute.For<IEmailTemplateRepository>();
        templates.GetAsync(EmailType.EmailConfirmation).Returns(new EmailTemplate
        {
            Type = EmailType.EmailConfirmation,
            Subject = "Assunto editado para {{nome}}",
            Markdown = "Corpo editado: [abrir]({{link}})",
            Html = "<p>Corpo editado: <a href=\"{{link}}\">abrir</a></p>",
            Text = "Corpo editado: abrir ({{link}})",
        });
        _unitOfWork.EmailTemplates.Returns(templates);
        var item = Claim(Item());
        EmailMessage? message = null;
        _sender.SendAsync(Arg.Do<EmailMessage>(m => message = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent());

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal("Assunto editado para Maria", message!.Subject);
        Assert.Contains($"<p>Corpo editado: <a href=\"https://moneymanager.com.br/confirm-email?token={Token}\">abrir</a></p>", message.Html);
        Assert.Contains($"Corpo editado: abrir (https://moneymanager.com.br/confirm-email?token={Token})", message.Text);
        await _outbox.Received(1).MarkSentAsync(item.Id, Now);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenTemplateReadFails_ShouldRetryLater()
    {
        // Arrange
        var templates = Substitute.For<IEmailTemplateRepository>();
        templates.GetAsync(Arg.Any<EmailType>()).ThrowsAsync(new TimeoutException("banco indisponível"));
        _unitOfWork.EmailTemplates.Returns(templates);
        var item = Claim(Item());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Retried);
        await _sender.DidNotReceive().SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());
        await _outbox.Received(1).ScheduleRetryAsync(item.Id, Now.AddMinutes(1), EmailOutboxProcessingService.UnexpectedErrorReason, Now);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithScriptInName_ShouldSendItEscapedInHtml()
    {
        // Arrange
        Claim(Item(name: "<script>alert(1)</script>"));
        EmailMessage? message = null;
        _sender.SendAsync(Arg.Do<EmailMessage>(m => message = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent());

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.DoesNotContain("<script>", message!.Html);
        Assert.Contains("&lt;script&gt;", message.Html);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    public async Task ProcessPendingAsync_WhenTransientFailure_ShouldRetryWithGrowingDelay(int attempts, int expectedMinutes)
    {
        // Arrange
        var item = Claim(Item(attempts));
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Transient("Resend respondeu 503"));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Retried);
        await _outbox.Received(1).ScheduleRetryAsync(item.Id, Now.AddMinutes(expectedMinutes), "Resend respondeu 503", Now);
        await _outbox.DidNotReceive().MarkFailedAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenTransientFailureAtMaxAttempts_ShouldFailDefinitively()
    {
        // Arrange
        var item = Claim(Item(attempts: Settings.MaxAttempts));
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Transient("Resend respondeu 429"));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Failed);
        await _outbox.Received(1).MarkFailedAsync(item.Id, "Resend respondeu 429", Now);
        await _outbox.DidNotReceive().ScheduleRetryAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenPermanentFailure_ShouldFailOnFirstAttempt()
    {
        // Arrange
        var item = Claim(Item(attempts: 1));
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Permanent("Resend respondeu 422 (validation_error)"));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Failed);
        await _outbox.Received(1).MarkFailedAsync(item.Id, "Resend respondeu 422 (validation_error)", Now);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenSenderThrows_ShouldRetryWithoutLoggingTheMessage()
    {
        // Arrange
        var item = Claim(Item(attempts: 1));
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException($"falhou para {Recipient}"));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Retried);
        await _outbox.Received(1).ScheduleRetryAsync(item.Id, Now.AddMinutes(1), EmailOutboxProcessingService.UnexpectedErrorReason, Now);
        AssertNoPersonalDataLogged();
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenHostStops_ShouldReturnItemToQueueAndRethrow()
    {
        // Arrange
        var item = Claim(Item());
        using var cts = new CancellationTokenSource();
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>())
            .Returns<Task<EmailSendResult>>(_ =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => _service.ProcessPendingAsync(Now, Settings, cts.Token));
        await _outbox.Received(1).ReturnToQueueAsync(item.Id, Now);
        await _outbox.DidNotReceive().MarkSentAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WithoutRecipient_ShouldFailWithoutSending()
    {
        // Arrange
        var item = Item();
        item.ToEmail = "";
        Claim(item);

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        await _outbox.Received(1).MarkFailedAsync(item.Id, EmailOutboxProcessingService.MissingRecipientReason, Now);
        await _sender.DidNotReceive().SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldReleaseStuckItemsBeforeClaiming()
    {
        // Arrange
        _outbox.ReleaseStuckAsync(Now.AddMinutes(-10), Settings.MaxAttempts, EmailOutboxProcessingService.StuckTooManyAttemptsReason, Now)
            .Returns(new EmailOutboxStuckRelease(2, 1));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(2, summary.Recovered);
        Assert.Equal(1, summary.FailedStuck);
        Received.InOrder(() =>
        {
            _outbox.ReleaseStuckAsync(Now.AddMinutes(-10), Settings.MaxAttempts, EmailOutboxProcessingService.StuckTooManyAttemptsReason, Now);
            _outbox.ClaimNextDueAsync(Now);
        });
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldStopAtMaxItemsPerCycle()
    {
        // Arrange
        _outbox.ClaimNextDueAsync(Now).Returns(_ => Item());
        var settings = Settings with { MaxItemsPerCycle = 3 };

        // Act
        var summary = await _service.ProcessPendingAsync(Now, settings, CancellationToken.None);

        // Assert
        Assert.Equal(3, summary.Sent);
        await _outbox.Received(3).ClaimNextDueAsync(Now);
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldNeverLogRecipientTokenOrContent()
    {
        // Arrange — um item de cada desfecho
        _outbox.ClaimNextDueAsync(Now).Returns(Item(), Item(), Item(attempts: Settings.MaxAttempts), (EmailOutboxItem?)null);
        _sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>()).Returns(
            EmailSendResult.Sent(),
            EmailSendResult.Transient("Resend respondeu 503"),
            EmailSendResult.Transient("Resend respondeu 503"));

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        AssertNoPersonalDataLogged();
    }

    [Fact]
    public async Task HasPendingWorkAsync_ShouldCheckDueAndStuckItems()
    {
        // Arrange
        _outbox.AnyDueAsync(Now).Returns(false);
        _outbox.AnyStuckAsync(Now.AddMinutes(-10)).Returns(true);

        // Act & Assert
        Assert.True(await _service.HasPendingWorkAsync(Now, Settings));

        _outbox.AnyStuckAsync(Now.AddMinutes(-10)).Returns(false);
        Assert.False(await _service.HasPendingWorkAsync(Now, Settings));
    }

    [Fact]
    public void GetRetryDelay_AfterLastConfiguredDelay_ShouldRepeatTheLargest()
    {
        // Assert
        Assert.Equal(TimeSpan.FromMinutes(60), Settings.GetRetryDelay(10));
        Assert.Equal(TimeSpan.FromMinutes(1), Settings.GetRetryDelay(0));
        Assert.Equal(TimeSpan.FromMinutes(1), (Settings with { RetryDelays = [] }).GetRetryDelay(3));
    }

    private void AssertNoPersonalDataLogged()
    {
        var logged = _processLogger.ReceivedCalls()
            .SelectMany(call => call.GetArguments())
            .SelectMany(Flatten)
            .ToList();

        Assert.NotEmpty(logged);
        Assert.DoesNotContain(logged, value => value.Contains(Recipient) || value.Contains(Token) || value.Contains("Confirme seu e-mail"));
    }

    private static IEnumerable<string> Flatten(object? argument) => argument switch
    {
        null => [],
        string text => [text],
        IDictionary<string, object?> data => data.SelectMany(p => Flatten(p.Value).Append(p.Key)),
        Exception ex => [ex.Message],
        _ => [argument.ToString() ?? string.Empty],
    };
}
