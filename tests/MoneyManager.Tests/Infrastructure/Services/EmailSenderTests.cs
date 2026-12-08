using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Enums;
using MoneyManager.Infrastructure.Services.Email;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Services;

public class EmailSenderTests
{
    private const string Recipient = "maria.sigilosa@exemplo.com";
    private const string Token = "token-sigiloso-123";

    private static readonly EmailMessage Message = new(
        OutboxItemId: "6650a1b2c3d4e5f6a7b8c9d0",
        UserId: "user-1",
        Type: EmailType.PasswordReset,
        To: Recipient,
        Subject: "Redefinição de senha",
        Html: $"<p><a href=\"https://moneymanager.com.br/reset-password?token={Token}\">Criar</a></p>",
        Text: $"https://moneymanager.com.br/reset-password?token={Token}");

    private const string UnsubscribeToken = "token-descadastro-sigiloso-456";

    private static readonly EmailMessage MessageWithHeaders = Message with
    {
        Type = EmailType.InactivityReminder,
        Headers = new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<https://api.moneymanager.com.br/api/email-preferences/inactivity-reminders/one-click?token={UnsubscribeToken}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        },
    };

    private static readonly EmailOptions ResendOptions = new()
    {
        Provider = EmailOptions.ResendProvider,
        ResendApiKey = "re_chave_de_teste",
        FromAddress = "nao-responder@moneymanager.com.br",
        FromName = "MoneyManager",
    };

    private static (ResendEmailSender Sender, StubHandler Handler, ListLogger<ResendEmailSender> Logger) CreateResend(
        HttpStatusCode status, string body = "{\"id\":\"re_1\"}", Exception? exception = null)
    {
        var handler = new StubHandler(status, body, exception);
        var client = new HttpClient(handler) { BaseAddress = EmailServiceCollectionExtensions.ResendBaseAddress };
        var logger = new ListLogger<ResendEmailSender>();
        return (new ResendEmailSender(client, Options.Create(ResendOptions), logger), handler, logger);
    }

    // --- Resend ---

    [Fact]
    public async Task Resend_WhenSuccess_ShouldPostEmailWithFromToSubjectHtmlAndText()
    {
        // Arrange
        var (sender, handler, _) = CreateResend(HttpStatusCode.OK);

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.Sent, result.Status);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("https://api.resend.com/emails", handler.Uri?.ToString());
        Assert.Equal("Bearer re_chave_de_teste", handler.Authorization);
        Assert.Equal($"email-outbox-{Message.OutboxItemId}", handler.IdempotencyKey);

        using var body = JsonDocument.Parse(handler.Body!);
        var root = body.RootElement;
        Assert.Equal("MoneyManager <nao-responder@moneymanager.com.br>", root.GetProperty("from").GetString());
        Assert.Equal([Recipient], root.GetProperty("to").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(Message.Subject, root.GetProperty("subject").GetString());
        Assert.Equal(Message.Html, root.GetProperty("html").GetString());
        Assert.Equal(Message.Text, root.GetProperty("text").GetString());
        Assert.False(root.TryGetProperty("headers", out _));
    }

    [Fact]
    public async Task Resend_WithHeaders_ShouldSendThemInTheHeadersField()
    {
        // Arrange
        var (sender, handler, logger) = CreateResend(HttpStatusCode.OK);

        // Act
        var result = await sender.SendAsync(MessageWithHeaders, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.Sent, result.Status);
        using var body = JsonDocument.Parse(handler.Body!);
        var headers = body.RootElement.GetProperty("headers");
        Assert.Equal(MessageWithHeaders.Headers!["List-Unsubscribe"], headers.GetProperty("List-Unsubscribe").GetString());
        Assert.Equal("List-Unsubscribe=One-Click", headers.GetProperty("List-Unsubscribe-Post").GetString());
        Assert.DoesNotContain(logger.Entries, entry => entry.Contains(UnsubscribeToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Resend_When429Or5xx_ShouldBeTransient(HttpStatusCode status)
    {
        // Arrange
        var (sender, _, _) = CreateResend(status, "{\"name\":\"rate_limit_exceeded\",\"message\":\"Too many requests\"}");

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.TransientFailure, result.Status);
        Assert.StartsWith($"Resend respondeu {(int)status}", result.Reason);
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Resend_WhenOther4xx_ShouldBePermanent(HttpStatusCode status)
    {
        // Arrange — a mensagem do Resend cita o destinatário e não pode ir para o motivo nem para o log
        var (sender, _, logger) = CreateResend(status,
            $"{{\"statusCode\":{(int)status},\"name\":\"validation_error\",\"message\":\"Invalid `to` field: {Recipient}\"}}");

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.PermanentFailure, result.Status);
        Assert.Equal($"Resend respondeu {(int)status} (validation_error)", result.Reason);
        Assert.DoesNotContain(Recipient, result.Reason);
        AssertNoPersonalData(logger);
    }

    [Fact]
    public async Task Resend_WithUnexpectedErrorBody_ShouldKeepOnlyTheStatus()
    {
        // Arrange
        var (sender, _, _) = CreateResend(HttpStatusCode.UnprocessableEntity, $"{{\"name\":\"Invalid {Recipient}\"}}");

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal("Resend respondeu 422", result.Reason);
    }

    [Fact]
    public async Task Resend_WhenNetworkFails_ShouldBeTransient()
    {
        // Arrange
        var (sender, _, logger) = CreateResend(HttpStatusCode.OK, exception: new HttpRequestException($"falhou {Recipient}"));

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.TransientFailure, result.Status);
        Assert.Equal("Falha de comunicação com o Resend", result.Reason);
        AssertNoPersonalData(logger);
    }

    [Fact]
    public async Task Resend_WhenTimeout_ShouldBeTransient()
    {
        // Arrange — tempo esgotado do HttpClient, sem cancelamento do host
        var (sender, _, _) = CreateResend(HttpStatusCode.OK, exception: new TaskCanceledException("timeout"));

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.TransientFailure, result.Status);
    }

    [Fact]
    public async Task Resend_WhenHostStops_ShouldRethrowCancellation()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (sender, _, _) = CreateResend(HttpStatusCode.OK, exception: new TaskCanceledException("cancelado"));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendAsync(Message, cts.Token));
    }

    [Fact]
    public async Task Resend_WhenSuccess_ShouldLogOnlyTypeAndIds()
    {
        // Arrange
        var (sender, _, logger) = CreateResend(HttpStatusCode.OK);

        // Act
        await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        var entry = Assert.Single(logger.Entries);
        Assert.Contains("PasswordReset", entry);
        Assert.Contains(Message.OutboxItemId, entry);
        Assert.Contains("user-1", entry);
        AssertNoPersonalData(logger);
    }

    [Theory]
    [InlineData("MoneyManager", "a@b.com", "MoneyManager <a@b.com>")]
    [InlineData("", "a@b.com", "a@b.com")]
    [InlineData(null, " a@b.com ", "a@b.com")]
    [InlineData("Money\"<Manager>", "a@b.com", "MoneyManager <a@b.com>")]
    public void FormatFrom_ShouldBuildTheSenderHeader(string? name, string address, string expected)
    {
        // Assert
        Assert.Equal(expected, ResendEmailSender.FormatFrom(name, address));
    }

    // --- Log ---

    [Fact]
    public async Task Log_ShouldReportSentAndLogOnlyTypeAndIds()
    {
        // Arrange
        var logger = new ListLogger<LogEmailSender>();
        var sender = new LogEmailSender(logger);

        // Act
        var result = await sender.SendAsync(Message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailSendStatus.Sent, result.Status);
        var entry = Assert.Single(logger.Entries);
        Assert.Contains("PasswordReset", entry);
        Assert.Contains(Message.OutboxItemId, entry);
        Assert.Contains("user-1", entry);
        AssertNoPersonalData(logger);
    }

    [Fact]
    public async Task Log_WithHeaders_ShouldLogOnlyTheHeaderNames()
    {
        // Arrange
        var logger = new ListLogger<LogEmailSender>();
        var sender = new LogEmailSender(logger);

        // Act
        await sender.SendAsync(MessageWithHeaders, CancellationToken.None);

        // Assert — o valor do List-Unsubscribe tem o token de desativação
        var entry = Assert.Single(logger.Entries);
        Assert.Contains("List-Unsubscribe, List-Unsubscribe-Post", entry);
        Assert.DoesNotContain(UnsubscribeToken, entry);
        Assert.DoesNotContain("One-Click", entry);
        AssertNoPersonalData(logger);
    }

    // --- Registro ---

    [Fact]
    public void AddEmailSender_WithoutConfiguration_ShouldUseLogProvider()
    {
        // Act
        using var provider = BuildProvider(new Dictionary<string, string?>());

        // Assert
        Assert.IsType<LogEmailSender>(provider.GetRequiredService<IEmailSender>());
        Assert.Empty(provider.GetRequiredService<IOptions<EmailOptions>>().Value.GetValidationErrors());
    }

    [Fact]
    public void AddEmailSender_WithResendAndKey_ShouldUseResendProvider()
    {
        // Act
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["Email:Provider"] = "Resend",
            ["Email:ResendApiKey"] = "re_123",
        });

        // Assert
        Assert.IsType<ResendEmailSender>(provider.GetRequiredService<IEmailSender>());
    }

    [Fact]
    public void AddEmailSender_WithResendWithoutKey_ShouldFailOptionsValidation()
    {
        // Arrange
        using var provider = BuildProvider(new Dictionary<string, string?> { ["Email:Provider"] = "Resend" });

        // Act
        var ex = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<EmailOptions>>().Value);

        // Assert
        Assert.Contains(ex.Failures, f => f.Contains("ResendApiKey"));
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEmailSender(configuration);
        return services.BuildServiceProvider();
    }

    private static void AssertNoPersonalData<T>(ListLogger<T> logger)
    {
        Assert.All(logger.Entries, entry =>
        {
            Assert.DoesNotContain(Recipient, entry);
            Assert.DoesNotContain(Token, entry);
            Assert.DoesNotContain(Message.Subject, entry);
        });
    }

    private sealed class StubHandler(HttpStatusCode status, string body, Exception? exception) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public Uri? Uri { get; private set; }
        public string? Authorization { get; private set; }
        public string? IdempotencyKey { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            IdempotencyKey = request.Headers.TryGetValues("Idempotency-Key", out var values) ? values.Single() : null;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            if (exception is not null)
                throw exception;

            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>Logger que guarda as mensagens formatadas e as exceções.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
    }
}
