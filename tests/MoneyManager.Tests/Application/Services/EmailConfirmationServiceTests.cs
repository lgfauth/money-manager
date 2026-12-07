using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class EmailConfirmationServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string TokenId = "6650a1b2c3d4e5f6a7b8c9d1";
    private const string Email = "ana@exemplo.com";
    private const string RawToken = "token-claro-do-link";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserTokenRepository _tokens = Substitute.For<IUserTokenRepository>();
    private readonly IEmailOutboxRepository _outbox = Substitute.For<IEmailOutboxRepository>();
    private readonly IEmailOutboxService _outboxService = Substitute.For<IEmailOutboxService>();
    private readonly IEmailConfirmationEnforcementService _enforcementService = Substitute.For<IEmailConfirmationEnforcementService>();
    private readonly ListLogger<EmailConfirmationService> _logger = new();
    private readonly EmailConfirmationService _service;

    public EmailConfirmationServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.UserTokens.Returns(_tokens);
        _unitOfWork.EmailOutbox.Returns(_outbox);
        _tokens.AddAsync(Arg.Any<UserToken>()).Returns(c => c.Arg<UserToken>());
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(default!, default, default).ReturnsForAnyArgs([]);
        _users.MarkEmailConfirmedAsync(default!, default!, default).ReturnsForAnyArgs(true);

        var timeProvider = new FixedTimeProvider(new DateTimeOffset(Now));
        _service = new EmailConfirmationService(
            _unitOfWork,
            new UserTokenService(_unitOfWork, timeProvider),
            _outboxService,
            new EmailOptions { WebBaseUrl = "https://moneymanager.com.br" },
            _enforcementService,
            timeProvider,
            _logger);
    }

    // --- Prazo ---

    [Fact]
    public void StartConfirmationPeriod_ShouldClearConfirmationAndSetSevenDayDeadline()
    {
        // Arrange
        var user = User(confirmedAt: Now.AddDays(-30));

        // Act
        _service.StartConfirmationPeriod(user);

        // Assert
        Assert.Null(user.EmailConfirmedAt);
        Assert.Equal(Now.AddDays(7), user.EmailConfirmationDeadline);
    }

    // --- Cadastro ---

    [Fact]
    public async Task QueueForRegistrationAsync_ShouldIssueSevenDayTokenAndQueueConfirmationLink()
    {
        // Act
        await _service.QueueForRegistrationAsync(User());

        // Assert
        var token = StoredToken();
        Assert.Equal(Now.AddDays(7), token.ExpiresAt);
        Assert.Equal(UserTokenPurpose.EmailConfirmation, token.Purpose);
        var placeholders = QueuedPlaceholders(EmailType.EmailConfirmation, Email);
        var link = placeholders[EmailTemplateCatalog.Link];
        Assert.StartsWith("https://moneymanager.com.br/confirm-email?token=", link);
        Assert.Equal(token.TokenHash, UserTokenService.Hash(Uri.UnescapeDataString(link.Split("token=")[1])));
        Assert.Equal("7 dias", placeholders[EmailTemplateCatalog.Validity]);
        Assert.Equal("Ana", placeholders[EmailTemplateCatalog.Name]);
    }

    [Fact]
    public async Task QueueForRegistrationAsync_WhenTheDatabaseFails_ShouldNotThrowAndLogWithoutPersonalData()
    {
        // Arrange
        _tokens.AddAsync(default!).ThrowsAsyncForAnyArgs(new TimeoutException($"falha com {Email}"));

        // Act
        await _service.QueueForRegistrationAsync(User());

        // Assert
        var entry = Assert.Single(_logger.Entries);
        Assert.Contains(UserId, entry);
        Assert.DoesNotContain(Email, entry);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    // --- Troca de e-mail ---

    [Fact]
    public async Task QueueForEmailChangeAsync_ShouldInvalidateTokensQueueConfirmationToNewAndNoticeToOld()
    {
        // Arrange
        var user = User(email: "novo@exemplo.com");

        // Act
        await _service.QueueForEmailChangeAsync(user, "antigo@exemplo.com");

        // Assert
        await _tokens.Received(1).InvalidateActiveAsync(UserId, UserTokenPurpose.EmailConfirmation, Now);
        Assert.Equal("novo@exemplo.com", StoredToken().Email);
        QueuedPlaceholders(EmailType.EmailConfirmation, "novo@exemplo.com");
        var notice = QueuedPlaceholders(EmailType.EmailChangedNotice, "antigo@exemplo.com");
        Assert.Equal("antigo@exemplo.com", notice[EmailTemplateCatalog.Email]);
        Assert.DoesNotContain(notice.Values, v => v.Contains("novo@exemplo.com"));
        // Novo prazo: a situação antiga do bloqueio sai do cache
        _enforcementService.Received(1).Forget(UserId);
    }

    [Fact]
    public async Task QueueForEmailChangeAsync_WhenConfirmationFails_ShouldStillQueueTheNotice()
    {
        // Arrange
        _tokens.AddAsync(default!).ThrowsAsyncForAnyArgs(new TimeoutException());

        // Act
        await _service.QueueForEmailChangeAsync(User(email: "novo@exemplo.com"), "antigo@exemplo.com");

        // Assert
        QueuedPlaceholders(EmailType.EmailChangedNotice, "antigo@exemplo.com");
    }

    [Fact]
    public async Task QueueForEmailChangeAsync_WhenNoticeFails_ShouldNotThrow()
    {
        // Arrange
        _outboxService.EnqueueAsync(
                EmailType.EmailChangedNotice,
                Arg.Any<string?>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyDictionary<string, string>>())
            .ThrowsAsync(new TimeoutException());

        // Act
        await _service.QueueForEmailChangeAsync(User(email: "novo@exemplo.com"), "antigo@exemplo.com");

        // Assert — só o aviso falhou; a confirmação foi enfileirada
        var entry = Assert.Single(_logger.Entries);
        Assert.Contains("aviso de troca", entry);
        Assert.DoesNotContain("@exemplo.com", entry);
        QueuedPlaceholders(EmailType.EmailConfirmation, "novo@exemplo.com");
    }

    // --- Reenvio ---

    [Fact]
    public async Task ResendAsync_WhenAllowed_ShouldInvalidatePreviousTokensAndQueueNewEmail()
    {
        // Arrange
        _users.GetByIdAsync(UserId).Returns(User());
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(UserId, EmailType.EmailConfirmation, Now.AddHours(-24))
            .Returns([Now.AddMinutes(-4)]);

        // Act
        var result = await _service.ResendAsync(UserId);

        // Assert
        Assert.Equal(ResendEmailConfirmationStatus.Sent, result.Status);
        await _tokens.Received(1).InvalidateActiveAsync(UserId, UserTokenPurpose.EmailConfirmation, Now);
        QueuedPlaceholders(EmailType.EmailConfirmation, Email);
    }

    [Fact]
    public async Task ResendAsync_LessThanThreeMinutesAfterTheLastEmail_ShouldRefuseWithTheWaitTime()
    {
        // Arrange
        _users.GetByIdAsync(UserId).Returns(User());
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(UserId, EmailType.EmailConfirmation, Now.AddHours(-24))
            .Returns([Now.AddMinutes(-1)]);

        // Act
        var ex = await Assert.ThrowsAsync<EmailSendLimitException>(() => _service.ResendAsync(UserId));

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(2), ex.RetryAfter);
        await _tokens.DidNotReceiveWithAnyArgs().InvalidateActiveAsync(default!, default, default);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task ResendAsync_AfterFiveEmailsInTheDay_ShouldRefuseUntilTheOldestLeavesTheWindow()
    {
        // Arrange — 5 envios nas últimas 24 horas, o mais antigo há 20 horas
        _users.GetByIdAsync(UserId).Returns(User());
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(UserId, EmailType.EmailConfirmation, Now.AddHours(-24))
            .Returns([Now.AddHours(-1), Now.AddHours(-2), Now.AddHours(-3), Now.AddHours(-4), Now.AddHours(-20)]);

        // Act
        var ex = await Assert.ThrowsAsync<EmailSendLimitException>(() => _service.ResendAsync(UserId));

        // Assert
        Assert.Equal(TimeSpan.FromHours(4), ex.RetryAfter);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task ResendAsync_WhenAlreadyConfirmed_ShouldSendNothing()
    {
        // Arrange
        _users.GetByIdAsync(UserId).Returns(User(confirmedAt: Now.AddDays(-1)));

        // Act
        var result = await _service.ResendAsync(UserId);

        // Assert
        Assert.Equal(ResendEmailConfirmationStatus.AlreadyConfirmed, result.Status);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task ResendAsync_ForDeletedUser_ShouldThrowNotFound()
    {
        // Arrange
        var user = User();
        user.IsDeleted = true;
        _users.GetByIdAsync(UserId).Returns(user);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ResendAsync(UserId));
    }

    // --- Confirmação pelo link ---

    [Fact]
    public async Task ConfirmAsync_WithValidToken_ShouldConfirmAndInvalidateOtherConfirmationTokens()
    {
        // Arrange
        var token = SetupToken();
        _users.GetByIdAsync(UserId).Returns(User());
        _tokens.TryConsumeAsync(TokenId, Now).Returns(true);

        // Act
        var result = await _service.ConfirmAsync(RawToken);

        // Assert
        Assert.Equal(ConfirmEmailStatus.Confirmed, result.Status);
        Received.InOrder(() =>
        {
            _tokens.TryConsumeAsync(TokenId, Now);
            _users.MarkEmailConfirmedAsync(UserId, Email, Now);
            _tokens.InvalidateActiveAsync(UserId, UserTokenPurpose.EmailConfirmation, Now);
        });
        Assert.Equal(Now, token.UsedAt);
        // Desbloqueio imediato, sem novo login
        _enforcementService.Received(1).Forget(UserId);
        Assert.NotEmpty(_logger.Informational);
        Assert.DoesNotContain(_logger.Entries.Concat(_logger.Informational), e => e.Contains(RawToken) || e.Contains(Email));
    }

    [Theory]
    [InlineData("expired", UserTokenException.ExpiredCode)]
    [InlineData("used", UserTokenException.UsedCode)]
    [InlineData("invalidated", UserTokenException.InvalidCode)]
    public async Task ConfirmAsync_WithUnusableToken_ShouldRefuseWithTheCode(string situation, string expectedCode)
    {
        // Arrange
        var token = SetupToken();
        switch (situation)
        {
            case "expired": token.ExpiresAt = Now.AddSeconds(-1); break;
            case "used": token.UsedAt = Now.AddDays(-1); break;
            case "invalidated": token.InvalidatedAt = Now.AddDays(-1); break;
        }
        _users.GetByIdAsync(UserId).Returns(User());

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConfirmAsync(RawToken));

        // Assert
        Assert.Equal(expectedCode, ex.Code);
        await _users.DidNotReceiveWithAnyArgs().MarkEmailConfirmedAsync(default!, default!, default);
        _enforcementService.DidNotReceiveWithAnyArgs().Forget(default!);
    }

    [Fact]
    public async Task ConfirmAsync_WithUnknownToken_ShouldRefuseAsInvalid()
    {
        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConfirmAsync("nao-existe"));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task ConfirmAsync_WithPasswordResetToken_ShouldRefuseAsInvalid()
    {
        // Arrange
        SetupToken().Purpose = UserTokenPurpose.PasswordReset;
        _users.GetByIdAsync(UserId).Returns(User());

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConfirmAsync(RawToken));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task ConfirmAsync_WithTokenForAnotherAddress_ShouldRefuseAsEmailMismatch()
    {
        // Arrange — e-mail trocado depois da emissão
        SetupToken();
        _users.GetByIdAsync(UserId).Returns(User(email: "novo@exemplo.com"));

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConfirmAsync(RawToken));

        // Assert
        Assert.Equal(UserTokenException.EmailMismatchCode, ex.Code);
        await _tokens.DidNotReceiveWithAnyArgs().TryConsumeAsync(default!, default);
    }

    [Fact]
    public async Task ConfirmAsync_WithSameAddressInOtherCase_ShouldConfirm()
    {
        // Arrange
        SetupToken();
        _users.GetByIdAsync(UserId).Returns(User(email: "Ana@Exemplo.com"));
        _tokens.TryConsumeAsync(TokenId, Now).Returns(true);

        // Act
        var result = await _service.ConfirmAsync(RawToken);

        // Assert — grava com o endereço exato da conta
        Assert.Equal(ConfirmEmailStatus.Confirmed, result.Status);
        await _users.Received(1).MarkEmailConfirmedAsync(UserId, "Ana@Exemplo.com", Now);
    }

    [Fact]
    public async Task ConfirmAsync_WhenAlreadyConfirmed_ShouldReturnAlreadyConfirmedEvenWithUsedToken()
    {
        // Arrange
        SetupToken().UsedAt = Now.AddDays(-1);
        _users.GetByIdAsync(UserId).Returns(User(confirmedAt: Now.AddDays(-1)));

        // Act
        var result = await _service.ConfirmAsync(RawToken);

        // Assert
        Assert.Equal(ConfirmEmailStatus.AlreadyConfirmed, result.Status);
        await _tokens.DidNotReceiveWithAnyArgs().TryConsumeAsync(default!, default);
        // Confirmado por outro caminho: um bloqueio ainda em cache também sai
        _enforcementService.Received(1).Forget(UserId);
    }

    [Fact]
    public async Task ConfirmAsync_ForDeletedUser_ShouldRefuseAsInvalid()
    {
        // Arrange
        SetupToken();
        var user = User();
        user.IsDeleted = true;
        _users.GetByIdAsync(UserId).Returns(user);

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConfirmAsync(RawToken));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task ConfirmAsync_WhenAnotherClickConfirmedFirst_ShouldReturnAlreadyConfirmed()
    {
        // Arrange — o consumo perde a corrida e o usuário já aparece confirmado na releitura
        SetupToken();
        _users.GetByIdAsync(UserId).Returns(User(), User(confirmedAt: Now));
        _tokens.TryConsumeAsync(TokenId, Now).Returns(false);
        _tokens.GetByIdAsync(TokenId).Returns(new UserToken { Id = TokenId, ExpiresAt = Now.AddDays(1), UsedAt = Now });

        // Act
        var result = await _service.ConfirmAsync(RawToken);

        // Assert
        Assert.Equal(ConfirmEmailStatus.AlreadyConfirmed, result.Status);
        await _users.DidNotReceiveWithAnyArgs().MarkEmailConfirmedAsync(default!, default!, default);
    }

    [Fact]
    public async Task ConfirmAsync_WhenEmailChangesBeforeSaving_ShouldRefuseAsEmailMismatch()
    {
        // Arrange — a gravação condicional não encontra mais o e-mail do token
        SetupToken();
        _users.GetByIdAsync(UserId).Returns(User());
        _tokens.TryConsumeAsync(TokenId, Now).Returns(true);
        _users.MarkEmailConfirmedAsync(UserId, Email, Now).Returns(false);

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConfirmAsync(RawToken));

        // Assert
        Assert.Equal(UserTokenException.EmailMismatchCode, ex.Code);
    }

    [Fact]
    public void BuildConfirmationLink_ShouldUseWebBaseUrlWithoutDoubleSlash()
    {
        // Arrange
        var service = new EmailConfirmationService(
            _unitOfWork,
            Substitute.For<IUserTokenService>(),
            _outboxService,
            new EmailOptions { WebBaseUrl = "http://localhost:3000/" },
            _enforcementService,
            TimeProvider.System,
            NullLogger<EmailConfirmationService>.Instance);

        // Act & Assert
        Assert.Equal("http://localhost:3000/confirm-email?token=abc_-1", service.BuildConfirmationLink("abc_-1"));
    }

    private UserToken SetupToken()
    {
        var token = new UserToken
        {
            Id = TokenId,
            UserId = UserId,
            Purpose = UserTokenPurpose.EmailConfirmation,
            TokenHash = UserTokenService.Hash(RawToken),
            Email = Email,
            ExpiresAt = Now.AddDays(3),
            CreatedAt = Now.AddDays(-4),
        };
        _tokens.GetByHashAsync(UserTokenService.Hash(RawToken)).Returns(token);
        return token;
    }

    private UserToken StoredToken()
        => (UserToken)_tokens.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IUserTokenRepository.AddAsync)).GetArguments()[0]!;

    private IReadOnlyDictionary<string, string> QueuedPlaceholders(EmailType type, string toEmail)
    {
        var call = _outboxService.ReceivedCalls().Single(c =>
            c.GetMethodInfo().Name == nameof(IEmailOutboxService.EnqueueAsync)
            && (EmailType)c.GetArguments()[0]! == type);
        var arguments = call.GetArguments();
        Assert.Equal(UserId, arguments[1]);
        Assert.Equal(toEmail, arguments[2]);
        return (IReadOnlyDictionary<string, string>)arguments[3]!;
    }

    private static User User(string email = Email, DateTime? confirmedAt = null) => new()
    {
        Id = UserId,
        Name = "Ana",
        Email = email,
        EmailConfirmedAt = confirmedAt,
        EmailConfirmationDeadline = Now.AddDays(3),
    };

    /// <summary>Logger que guarda as mensagens formatadas.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // Só avisos e erros entram na lista (os informativos não importam para estes testes)
            if (logLevel >= LogLevel.Warning)
                Entries.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
            else
                Informational.Add(formatter(state, exception));
        }

        public List<string> Informational { get; } = [];
    }
}
