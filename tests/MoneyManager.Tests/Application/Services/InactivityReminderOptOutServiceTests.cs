using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InactivityReminderOptOutServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string RawToken = "token-claro-de-desativacao";
    private const string Email = "ana@exemplo.com";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserSettingsRepository _settings = Substitute.For<IUserSettingsRepository>();
    private readonly IUserTokenService _tokens = Substitute.For<IUserTokenService>();
    private readonly ListLogger<InactivityReminderOptOutService> _logger = new();
    private readonly InactivityReminderOptOutService _service;

    public InactivityReminderOptOutServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.UserSettings.Returns(_settings);
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, Email = Email, Name = "Ana" });
        _settings.DisableInactivityRemindersAsync(UserId, Arg.Any<DateTime>())
            .Returns(c => new UserSettings { UserId = UserId, InactivityRemindersDisabledAt = c.ArgAt<DateTime>(1) });
        _tokens.ValidateReusableAsync(RawToken, UserTokenPurpose.InactivityReminderOptOut)
            .Returns(new UserToken { UserId = UserId, Purpose = UserTokenPurpose.InactivityReminderOptOut, Email = Email });
        _service = new InactivityReminderOptOutService(
            _unitOfWork, _tokens, new FixedTimeProvider(new DateTimeOffset(Now)), _logger);
    }

    [Fact]
    public async Task OptOutByTokenAsync_WithValidToken_ShouldDisableRemindersOfTheTokenOwner()
    {
        // Act
        var result = await _service.OptOutByTokenAsync(RawToken);

        // Assert
        Assert.False(result.Enabled);
        Assert.Equal(Now, result.DisabledAt);
        await _settings.Received(1).DisableInactivityRemindersAsync(UserId, Now);
    }

    [Fact]
    public async Task OptOutByTokenAsync_UsedTwice_ShouldSucceedBothTimes()
    {
        // Act
        await _service.OptOutByTokenAsync(RawToken);
        var second = await _service.OptOutByTokenAsync(RawToken);

        // Assert — a data original é mantida pelo repositório (testado no repositório)
        Assert.False(second.Enabled);
        await _settings.Received(2).DisableInactivityRemindersAsync(UserId, Arg.Any<DateTime>());
    }

    [Theory]
    [InlineData(UserTokenException.ExpiredCode)]
    [InlineData(UserTokenException.InvalidCode)]
    public async Task OptOutByTokenAsync_WithRefusedToken_ShouldThrowAndNotDisable(string code)
    {
        // Arrange
        _tokens.ValidateReusableAsync(RawToken, UserTokenPurpose.InactivityReminderOptOut)
            .Throws(code == UserTokenException.ExpiredCode ? UserTokenException.Expired() : UserTokenException.Invalid());

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.OptOutByTokenAsync(RawToken));
        Assert.Equal(code, ex.Code);
        await _settings.DidNotReceive().DisableInactivityRemindersAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OptOutByTokenAsync_WhenUserIsDeletedOrMissing_ShouldThrowInvalid(bool softDeleted)
    {
        // Arrange
        _users.GetByIdAsync(UserId).Returns(softDeleted ? new User { Id = UserId, IsDeleted = true } : null);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.OptOutByTokenAsync(RawToken));
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
        await _settings.DidNotReceive().DisableInactivityRemindersAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task OptOutByTokenAsync_ShouldNeverLogTokenOrEmail()
    {
        // Act
        await _service.OptOutByTokenAsync(RawToken);
        _tokens.ValidateReusableAsync("outro", UserTokenPurpose.InactivityReminderOptOut).Throws(UserTokenException.Invalid());
        await _service.TryOptOutByTokenAsync("outro");

        // Assert
        Assert.NotEmpty(_logger.Entries);
        Assert.All(_logger.Entries, entry =>
        {
            Assert.DoesNotContain(RawToken, entry);
            Assert.DoesNotContain("outro", entry);
            Assert.DoesNotContain(Email, entry);
        });
    }

    [Fact]
    public async Task TryOptOutByTokenAsync_WithValidToken_ShouldReturnTrue()
    {
        Assert.True(await _service.TryOptOutByTokenAsync(RawToken));
        await _settings.Received(1).DisableInactivityRemindersAsync(UserId, Now);
    }

    [Fact]
    public async Task TryOptOutByTokenAsync_WithRefusedToken_ShouldReturnFalseWithoutThrowing()
    {
        // Arrange
        _tokens.ValidateReusableAsync("vencido", UserTokenPurpose.InactivityReminderOptOut).Throws(UserTokenException.Expired());

        // Act
        var result = await _service.TryOptOutByTokenAsync("vencido");

        // Assert
        Assert.False(result);
        await _settings.DidNotReceive().DisableInactivityRemindersAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TryOptOutByTokenAsync_WithoutToken_ShouldReturnFalseWithoutLookingUp(string? rawToken)
    {
        Assert.False(await _service.TryOptOutByTokenAsync(rawToken));
        await _tokens.DidNotReceive().ValidateReusableAsync(Arg.Any<string>(), Arg.Any<UserTokenPurpose>());
    }

    [Fact]
    public void BuildOptOutPageLink_ShouldPointToTheWebPageWithTheEscapedToken()
    {
        Assert.Equal(
            "https://moneymanager.com.br/email-preferences/opt-out?token=a%2Bb",
            InactivityReminderOptOutService.BuildOptOutPageLink("https://moneymanager.com.br/", "a+b"));
    }

    [Fact]
    public void BuildOneClickLink_ShouldPointToTheApiWithTheEscapedToken()
    {
        Assert.Equal(
            "https://api.moneymanager.com.br/api/email-preferences/inactivity-reminders/one-click?token=a%2Bb",
            InactivityReminderOptOutService.BuildOneClickLink("https://api.moneymanager.com.br/", "a+b"));
    }

    [Fact]
    public void BuildUnsubscribeHeaders_ShouldHaveTheOneClickLinkAndThePostHeader()
    {
        // Act
        var headers = InactivityReminderOptOutService.BuildUnsubscribeHeaders("https://api.moneymanager.com.br", "tok");

        // Assert — formato pedido por Gmail e Yahoo (RFC 2369 e RFC 8058)
        Assert.Equal(2, headers.Count);
        Assert.Equal(
            "<https://api.moneymanager.com.br/api/email-preferences/inactivity-reminders/one-click?token=tok>",
            headers["List-Unsubscribe"]);
        Assert.Equal("List-Unsubscribe=One-Click", headers["List-Unsubscribe-Post"]);
    }

    [Fact]
    public void TokenValidity_ShouldBe90Days()
    {
        Assert.Equal(TimeSpan.FromDays(90), InactivityReminderOptOutService.TokenValidity);
    }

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
