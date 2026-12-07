using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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

public class PasswordResetServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string TokenId = "6650a1b2c3d4e5f6a7b8c9d1";
    private const string Email = "ana@exemplo.com";
    private const string RawToken = "token-claro-do-link";
    private const string OldPassword = "SenhaAntiga#2025";
    private const string NewPassword = "SenhaNova#2026x";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserTokenRepository _tokens = Substitute.For<IUserTokenRepository>();
    private readonly IEmailOutboxRepository _outbox = Substitute.For<IEmailOutboxRepository>();
    private readonly IEmailOutboxService _outboxService = Substitute.For<IEmailOutboxService>();
    private readonly IEmailConfirmationEnforcementService _enforcementService = Substitute.For<IEmailConfirmationEnforcementService>();
    private readonly ListLogger<PasswordResetService> _logger = new();
    private readonly DelayRecordingTimeProvider _timeProvider = new(new DateTimeOffset(Now));
    private readonly PasswordResetService _service;

    public PasswordResetServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.UserTokens.Returns(_tokens);
        _unitOfWork.EmailOutbox.Returns(_outbox);
        _tokens.AddAsync(Arg.Any<UserToken>()).Returns(c => c.Arg<UserToken>());
        _tokens.TryConsumeAsync(default!, default).ReturnsForAnyArgs(true);
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(default!, default, default).ReturnsForAnyArgs([]);

        _service = new PasswordResetService(
            _unitOfWork,
            new UserTokenService(_unitOfWork, _timeProvider),
            _outboxService,
            new EmailOptions { WebBaseUrl = "https://moneymanager.com.br" },
            _enforcementService,
            _timeProvider,
            _logger);
    }

    // --- Pedido do link ---

    [Fact]
    public async Task RequestAsync_WithExistingAccount_ShouldIssueOneHourTokenAndQueueResetLink()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());

        // Act
        var response = await _service.RequestAsync(Email);

        // Assert
        Assert.Equal(PasswordResetService.RequestMessage, response.Message);
        var token = StoredToken();
        Assert.Equal(UserTokenPurpose.PasswordReset, token.Purpose);
        Assert.Equal(Now.AddHours(1), token.ExpiresAt);
        Assert.Equal(Email, token.Email);

        var placeholders = QueuedPlaceholders(EmailType.PasswordReset);
        Assert.Equal("Ana", placeholders[EmailTemplateCatalog.Name]);
        Assert.Equal("1 hora", placeholders[EmailTemplateCatalog.Validity]);
        var link = placeholders[EmailTemplateCatalog.Link];
        Assert.StartsWith("https://moneymanager.com.br/reset-password?token=", link);

        // Só o hash vai para o banco; o token em texto claro só aparece no link
        var rawToken = Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + 6)..]);
        Assert.Equal(UserTokenService.Hash(rawToken), token.TokenHash);
        Assert.NotEqual(rawToken, token.TokenHash);
    }

    [Fact]
    public async Task RequestAsync_ShouldTrimTheEmailBeforeLookingUpTheAccount()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());

        // Act
        await _service.RequestAsync($"  {Email} ");

        // Assert
        await _users.Received(1).GetByEmailAsync(Email);
        QueuedPlaceholders(EmailType.PasswordReset);
    }

    [Fact]
    public async Task RequestAsync_NewRequest_ShouldInvalidatePreviousResetLinks()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());

        // Act
        await _service.RequestAsync(Email);

        // Assert
        await _tokens.Received(1).InvalidateActiveAsync(UserId, UserTokenPurpose.PasswordReset, Now);
    }

    [Fact]
    public async Task RequestAsync_WithUnknownEmail_ShouldAnswerTheSameWithoutQueueing()
    {
        // Act
        var response = await _service.RequestAsync("ninguem@exemplo.com");

        // Assert
        Assert.Equal(PasswordResetService.RequestMessage, response.Message);
        await _tokens.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task RequestAsync_WithDeletedAccount_ShouldAnswerTheSameWithoutQueueing()
    {
        // Arrange
        var user = User();
        user.IsDeleted = true;
        _users.GetByEmailAsync(Email).Returns(user);

        // Act
        var response = await _service.RequestAsync(Email);

        // Assert
        Assert.Equal(PasswordResetService.RequestMessage, response.Message);
        await _tokens.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task RequestAsync_WithinThreeMinutesOfTheLastLink_ShouldAnswerTheSameWithoutQueueing()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(UserId, EmailType.PasswordReset, Now - EmailSendLimits.Window)
            .Returns([Now.AddMinutes(-2)]);

        // Act
        var response = await _service.RequestAsync(Email);

        // Assert
        Assert.Equal(PasswordResetService.RequestMessage, response.Message);
        await _tokens.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _tokens.DidNotReceiveWithAnyArgs().InvalidateActiveAsync(default!, default, default);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task RequestAsync_AfterFiveLinksInTheDay_ShouldAnswerTheSameWithoutQueueing()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());
        _outbox.GetCreatedAtByUserAndTypeSinceAsync(UserId, EmailType.PasswordReset, Now - EmailSendLimits.Window)
            .Returns([Now.AddHours(-20), Now.AddHours(-10), Now.AddHours(-5), Now.AddHours(-2), Now.AddMinutes(-30)]);

        // Act
        var response = await _service.RequestAsync(Email);

        // Assert
        Assert.Equal(PasswordResetService.RequestMessage, response.Message);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    [Fact]
    public async Task RequestAsync_WhenQueueFails_ShouldAnswerTheSameAndLogOnlyTheUserId()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());
        _outboxService.EnqueueAsync(default, default, default!, default!).ThrowsAsyncForAnyArgs(new TimeoutException());

        // Act
        var response = await _service.RequestAsync(Email);

        // Assert
        Assert.Equal(PasswordResetService.RequestMessage, response.Message);
        var entry = Assert.Single(_logger.Entries);
        Assert.Contains(UserId, entry);
        Assert.DoesNotContain(Email, entry);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestAsync_ShouldWaitUntilTheMinimumResponseTimeWhetherTheAccountExistsOrNot(bool accountExists)
    {
        // Arrange
        if (accountExists)
            _users.GetByEmailAsync(Email).Returns(User());

        // Act
        await _service.RequestAsync(Email);

        // Assert
        var delay = Assert.Single(_timeProvider.Delays);
        Assert.True(delay > TimeSpan.Zero && delay <= PasswordResetService.MinimumResponseTime, $"Espera: {delay}");
        Assert.True(delay > PasswordResetService.MinimumResponseTime - TimeSpan.FromMilliseconds(300), $"Espera: {delay}");
    }

    [Fact]
    public async Task RequestAsync_WhenAccountLookupFails_ShouldStillWaitTheMinimumTimeBeforeFailing()
    {
        // Arrange
        _users.GetByEmailAsync(Email).ThrowsAsync(new TimeoutException());

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() => _service.RequestAsync(Email));
        Assert.Single(_timeProvider.Delays);
    }

    [Fact]
    public async Task RequestAsync_ShouldNeverLogTheEmailNorTheToken()
    {
        // Arrange
        _users.GetByEmailAsync(Email).Returns(User());

        // Act
        await _service.RequestAsync(Email);

        // Assert
        var link = QueuedPlaceholders(EmailType.PasswordReset)[EmailTemplateCatalog.Link];
        var rawToken = link[(link.IndexOf("token=", StringComparison.Ordinal) + 6)..];
        Assert.All(_logger.Entries.Concat(_logger.Informational), entry =>
        {
            Assert.DoesNotContain(Email, entry);
            Assert.DoesNotContain(rawToken, entry);
        });
    }

    // --- Redefinição ---

    [Fact]
    public async Task ResetAsync_WithValidToken_ShouldChangePasswordAndEndRenewableSessions()
    {
        // Arrange
        var user = User(confirmedAt: Now.AddDays(-10));
        user.RefreshToken = "refresh-antigo";
        user.RefreshTokenExpiry = Now.AddDays(5);
        SetupUser(user);
        SetupToken();

        // Act
        await _service.ResetAsync(RawToken, NewPassword);

        // Assert
        var saved = SavedUser();
        Assert.True(BCrypt.Net.BCrypt.Verify(NewPassword, saved.PasswordHash));
        Assert.False(BCrypt.Net.BCrypt.Verify(OldPassword, saved.PasswordHash));
        Assert.Null(saved.RefreshToken);
        Assert.Null(saved.RefreshTokenExpiry);
        Assert.Equal(Now.AddDays(-10), saved.EmailConfirmedAt);
        await _tokens.Received(1).TryConsumeAsync(TokenId, Now);
        await _tokens.Received(1).InvalidateActiveAsync(UserId, UserTokenPurpose.PasswordReset, Now);
        await _tokens.DidNotReceive().InvalidateActiveAsync(UserId, UserTokenPurpose.EmailConfirmation, Arg.Any<DateTime>());
        // E-mail já estava confirmado: a situação do bloqueio não muda
        _enforcementService.DidNotReceiveWithAnyArgs().Forget(default!);
    }

    [Fact]
    public async Task ResetAsync_ShouldQueuePasswordChangedNoticeToTheAccountEmail()
    {
        // Arrange
        SetupUser(User());
        SetupToken();

        // Act
        await _service.ResetAsync(RawToken, NewPassword);

        // Assert
        var placeholders = QueuedPlaceholders(EmailType.PasswordChanged);
        Assert.Equal("Ana", placeholders[EmailTemplateCatalog.Name]);
        Assert.Equal(Email, placeholders[EmailTemplateCatalog.Email]);
    }

    [Fact]
    public async Task ResetAsync_WithUnconfirmedEmail_ShouldConfirmItAndInvalidateConfirmationLinks()
    {
        // Arrange
        SetupUser(User(confirmedAt: null));
        SetupToken();

        // Act
        await _service.ResetAsync(RawToken, NewPassword);

        // Assert
        Assert.Equal(Now, SavedUser().EmailConfirmedAt);
        await _tokens.Received(1).InvalidateActiveAsync(UserId, UserTokenPurpose.EmailConfirmation, Now);
        // Sai do bloqueio na próxima requisição
        _enforcementService.Received(1).Forget(UserId);
    }

    [Fact]
    public async Task ResetAsync_WhenNoticeFails_ShouldKeepTheNewPasswordAndLogOnlyTheUserId()
    {
        // Arrange
        SetupUser(User());
        SetupToken();
        _outboxService.EnqueueAsync(default, default, default!, default!).ThrowsAsyncForAnyArgs(new TimeoutException());

        // Act
        await _service.ResetAsync(RawToken, NewPassword);

        // Assert
        Assert.True(BCrypt.Net.BCrypt.Verify(NewPassword, SavedUser().PasswordHash));
        var entry = Assert.Single(_logger.Entries);
        Assert.Contains(UserId, entry);
        Assert.DoesNotContain(Email, entry);
    }

    [Fact]
    public async Task ResetAsync_WithExpiredToken_ShouldThrowExpiredWithoutChangingThePassword()
    {
        // Arrange
        SetupUser(User());
        var token = SetupToken();
        token.ExpiresAt = Now.AddMinutes(-1);

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.ExpiredCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_WithUsedToken_ShouldThrowUsedWithoutChangingThePassword()
    {
        // Arrange
        SetupUser(User());
        var token = SetupToken();
        token.UsedAt = Now.AddMinutes(-5);

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.UsedCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_WithReplacedToken_ShouldThrowInvalid()
    {
        // Arrange
        SetupUser(User());
        var token = SetupToken();
        token.InvalidatedAt = Now.AddMinutes(-5);

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_WithUnknownToken_ShouldThrowInvalid()
    {
        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync("desconhecido", NewPassword));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_WithEmailConfirmationToken_ShouldThrowInvalid()
    {
        // Arrange
        SetupUser(User());
        var token = SetupToken();
        token.Purpose = UserTokenPurpose.EmailConfirmation;

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_AfterEmailChange_ShouldThrowEmailMismatch()
    {
        // Arrange
        SetupUser(User(email: "novo@exemplo.com"));
        SetupToken();

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.EmailMismatchCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_ForDeletedAccount_ShouldThrowInvalid()
    {
        // Arrange
        var user = User();
        user.IsDeleted = true;
        SetupUser(user);
        SetupToken();

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task ResetAsync_WhenAnotherRequestUsedTheTokenFirst_ShouldThrowUsed()
    {
        // Arrange
        SetupUser(User());
        var token = SetupToken();
        _tokens.TryConsumeAsync(TokenId, Now).Returns(false);
        _tokens.GetByIdAsync(TokenId).Returns(new UserToken
        {
            Id = TokenId,
            UserId = UserId,
            Purpose = UserTokenPurpose.PasswordReset,
            Email = Email,
            ExpiresAt = token.ExpiresAt,
            UsedAt = Now,
        });

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ResetAsync(RawToken, NewPassword));

        // Assert
        Assert.Equal(UserTokenException.UsedCode, ex.Code);
        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public void BuildResetLink_ShouldUseWebBaseUrlWithoutDoubleSlash()
    {
        // Arrange
        var service = new PasswordResetService(
            _unitOfWork,
            Substitute.For<IUserTokenService>(),
            _outboxService,
            new EmailOptions { WebBaseUrl = "http://localhost:3000/" },
            _enforcementService,
            TimeProvider.System,
            NullLogger<PasswordResetService>.Instance);

        // Act & Assert
        Assert.Equal("http://localhost:3000/reset-password?token=abc_-1", service.BuildResetLink("abc_-1"));
    }

    private async Task AssertNothingChangedAsync()
    {
        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
        await _tokens.DidNotReceiveWithAnyArgs().InvalidateActiveAsync(default!, default, default);
        await _outboxService.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
    }

    private void SetupUser(User user) => _users.GetByIdAsync(user.Id).Returns(user);

    private UserToken SetupToken()
    {
        var token = new UserToken
        {
            Id = TokenId,
            UserId = UserId,
            Purpose = UserTokenPurpose.PasswordReset,
            TokenHash = UserTokenService.Hash(RawToken),
            Email = Email,
            ExpiresAt = Now.AddMinutes(40),
            CreatedAt = Now.AddMinutes(-20),
        };
        _tokens.GetByHashAsync(UserTokenService.Hash(RawToken)).Returns(token);
        return token;
    }

    private User SavedUser()
        => (User)_users.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IUserRepository.UpdateAsync)).GetArguments()[0]!;

    private UserToken StoredToken()
        => (UserToken)_tokens.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IUserTokenRepository.AddAsync)).GetArguments()[0]!;

    private IReadOnlyDictionary<string, string> QueuedPlaceholders(EmailType type)
    {
        var call = _outboxService.ReceivedCalls().Single(c =>
            c.GetMethodInfo().Name == nameof(IEmailOutboxService.EnqueueAsync)
            && (EmailType)c.GetArguments()[0]! == type);
        var arguments = call.GetArguments();
        Assert.Equal(UserId, arguments[1]);
        Assert.Equal(Email, arguments[2]);
        return (IReadOnlyDictionary<string, string>)arguments[3]!;
    }

    private static User User(string email = Email, DateTime? confirmedAt = null) => new()
    {
        Id = UserId,
        Name = "Ana",
        Email = email,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(OldPassword),
        EmailConfirmedAt = confirmedAt,
        EmailConfirmationDeadline = Now.AddDays(3),
    };

    /// <summary>
    /// Relógio parado que registra as esperas pedidas (<c>Task.Delay</c>) e as libera na hora, para o
    /// tempo mínimo de resposta não deixar os testes lentos.
    /// </summary>
    private sealed class DelayRecordingTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public List<TimeSpan> Delays { get; } = [];

        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (Delays)
                Delays.Add(dueTime);
            ThreadPool.QueueUserWorkItem(_ => callback(state));
            return new NoopTimer();
        }

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>Logger que guarda as mensagens formatadas.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public List<string> Informational { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // Avisos e erros em Entries; os informativos à parte
            if (logLevel >= LogLevel.Warning)
                Entries.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
            else
                Informational.Add(formatter(state, exception));
        }
    }
}
