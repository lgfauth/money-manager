using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class UserTokenServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string Email = "ana@exemplo.com";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserTokenRepository _tokens = Substitute.For<IUserTokenRepository>();
    private readonly UserTokenService _service;

    public UserTokenServiceTests()
    {
        _unitOfWork.UserTokens.Returns(_tokens);
        _tokens.AddAsync(Arg.Any<UserToken>()).Returns(c => c.Arg<UserToken>());
        _service = new UserTokenService(_unitOfWork, new FixedTimeProvider(new DateTimeOffset(Now)));
    }

    // --- Emissão ---

    [Fact]
    public async Task IssueAsync_ShouldStoreOnlyTheHashWithPurposeEmailAndValidity()
    {
        // Act
        var rawToken = await _service.IssueAsync(UserId, UserTokenPurpose.EmailConfirmation, Email, TimeSpan.FromDays(7));

        // Assert — o texto claro nunca vai para o banco
        await _tokens.Received(1).AddAsync(Arg.Is<UserToken>(t =>
            t.UserId == UserId
            && t.Purpose == UserTokenPurpose.EmailConfirmation
            && t.Email == Email
            && t.TokenHash == UserTokenService.Hash(rawToken)
            && t.TokenHash != rawToken
            && !t.TokenHash.Contains(rawToken)
            && t.ExpiresAt == Now.AddDays(7)
            && t.CreatedAt == Now
            && t.UsedAt == null
            && t.InvalidatedAt == null));
    }

    [Fact]
    public async Task IssueAsync_ShouldInvalidatePreviousTokensOfThePurposeBeforeStoringTheNewOne()
    {
        // Act
        await _service.IssueAsync(UserId, UserTokenPurpose.PasswordReset, Email, TimeSpan.FromHours(1));

        // Assert
        Received.InOrder(() =>
        {
            _tokens.InvalidateActiveAsync(UserId, UserTokenPurpose.PasswordReset, Now);
            _tokens.AddAsync(Arg.Any<UserToken>());
        });
    }

    [Fact]
    public async Task IssueAsync_ShouldReturnUrlSafeRandomTokensOf256Bits()
    {
        // Act
        var tokens = new HashSet<string>();
        for (var i = 0; i < 50; i++)
            tokens.Add(await _service.IssueAsync(UserId, UserTokenPurpose.EmailConfirmation, Email, TimeSpan.FromDays(7)));

        // Assert — 32 bytes em Base64Url = 43 caracteres, sem caracteres que precisem de escape
        Assert.Equal(50, tokens.Count);
        Assert.All(tokens, t =>
        {
            Assert.Equal(43, t.Length);
            Assert.Matches("^[A-Za-z0-9_-]+$", t);
        });
    }

    [Theory]
    [InlineData("", Email)]
    [InlineData(UserId, "")]
    public async Task IssueAsync_WithoutUserOrEmail_ShouldThrowWithoutStoring(string userId, string email)
    {
        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.IssueAsync(userId, UserTokenPurpose.EmailConfirmation, email, TimeSpan.FromDays(7)));
        await _tokens.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Fact]
    public void Hash_ShouldBeLowercaseHexSha256()
    {
        // Assert — vetor conhecido do SHA-256
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", UserTokenService.Hash("abc"));
    }

    // --- Busca ---

    [Fact]
    public async Task FindAsync_ShouldLookUpByHashAndPurpose()
    {
        // Arrange
        var token = Token();
        _tokens.GetByHashAsync(UserTokenService.Hash("token-claro")).Returns(token);

        // Act & Assert
        Assert.Same(token, await _service.FindAsync("token-claro", UserTokenPurpose.EmailConfirmation));
        Assert.Null(await _service.FindAsync("token-claro", UserTokenPurpose.PasswordReset));
    }

    [Fact]
    public async Task FindAsync_WithUnknownOrEmptyToken_ShouldReturnNull()
    {
        // Act & Assert
        Assert.Null(await _service.FindAsync("desconhecido", UserTokenPurpose.EmailConfirmation));
        Assert.Null(await _service.FindAsync("  ", UserTokenPurpose.EmailConfirmation));
        await _tokens.DidNotReceive().GetByHashAsync(UserTokenService.Hash("  "));
    }

    // --- Consumo ---

    [Fact]
    public async Task ConsumeAsync_WithValidToken_ShouldMarkAsUsedAtomically()
    {
        // Arrange
        var token = Token();
        _tokens.TryConsumeAsync(token.Id, Now).Returns(true);

        // Act
        await _service.ConsumeAsync(token);

        // Assert
        await _tokens.Received(1).TryConsumeAsync(token.Id, Now);
        Assert.Equal(Now, token.UsedAt);
    }

    [Fact]
    public async Task ConsumeAsync_WithUsedToken_ShouldThrowUsed()
    {
        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConsumeAsync(Token(usedAt: Now.AddMinutes(-1))));

        // Assert — nem tenta consumir
        Assert.Equal(UserTokenException.UsedCode, ex.Code);
        await _tokens.DidNotReceiveWithAnyArgs().TryConsumeAsync(default!, default);
    }

    [Fact]
    public async Task ConsumeAsync_WithInvalidatedToken_ShouldThrowInvalid()
    {
        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConsumeAsync(Token(invalidatedAt: Now.AddMinutes(-1))));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task ConsumeAsync_WithTokenExpiringNow_ShouldThrowExpired()
    {
        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConsumeAsync(Token(expiresAt: Now)));

        // Assert
        Assert.Equal(UserTokenException.ExpiredCode, ex.Code);
        await _tokens.DidNotReceiveWithAnyArgs().TryConsumeAsync(default!, default);
    }

    [Fact]
    public async Task ConsumeAsync_WhenAnotherRequestConsumedFirst_ShouldThrowUsed()
    {
        // Arrange — leitura válida, mas o consumo condicional não encontra mais o token livre
        var token = Token();
        _tokens.TryConsumeAsync(token.Id, Now).Returns(false);
        _tokens.GetByIdAsync(token.Id).Returns(Token(usedAt: Now));

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConsumeAsync(token));

        // Assert
        Assert.Equal(UserTokenException.UsedCode, ex.Code);
    }

    [Fact]
    public async Task ConsumeAsync_WhenTokenWasInvalidatedAfterReading_ShouldThrowInvalid()
    {
        // Arrange
        var token = Token();
        _tokens.TryConsumeAsync(token.Id, Now).Returns(false);
        _tokens.GetByIdAsync(token.Id).Returns(Token(invalidatedAt: Now));

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConsumeAsync(token));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task ConsumeAsync_WhenTokenDisappearedAfterReading_ShouldThrowInvalid()
    {
        // Arrange
        var token = Token();
        _tokens.TryConsumeAsync(token.Id, Now).Returns(false);
        _tokens.GetByIdAsync(token.Id).Returns((UserToken?)null);

        // Act
        var ex = await Assert.ThrowsAsync<UserTokenException>(() => _service.ConsumeAsync(token));

        // Assert
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task InvalidateAllAsync_ShouldInvalidateActiveTokensOfThePurpose()
    {
        // Act
        await _service.InvalidateAllAsync(UserId, UserTokenPurpose.EmailConfirmation);

        // Assert
        await _tokens.Received(1).InvalidateActiveAsync(UserId, UserTokenPurpose.EmailConfirmation, Now);
    }

    // --- Tokens reutilizáveis (desativação dos lembretes de ausência) ---

    [Fact]
    public async Task IssueReusableAsync_ShouldStoreTheHashWithoutInvalidatingPreviousTokens()
    {
        // Act
        var rawToken = await _service.IssueReusableAsync(
            UserId, UserTokenPurpose.InactivityReminderOptOut, Email, TimeSpan.FromDays(90));

        // Assert — o token anterior continua valendo
        await _tokens.DidNotReceive().InvalidateActiveAsync(
            Arg.Any<string>(), Arg.Any<UserTokenPurpose>(), Arg.Any<DateTime>());
        await _tokens.Received(1).AddAsync(Arg.Is<UserToken>(t =>
            t.UserId == UserId
            && t.Purpose == UserTokenPurpose.InactivityReminderOptOut
            && t.TokenHash == UserTokenService.Hash(rawToken)
            && t.ExpiresAt == Now.AddDays(90)));
    }

    [Fact]
    public async Task IssueReusableAsync_WithoutEmail_ShouldThrow()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.IssueReusableAsync(UserId, UserTokenPurpose.InactivityReminderOptOut, " ", TimeSpan.FromDays(90)));
    }

    [Fact]
    public async Task ValidateReusableAsync_WithValidToken_ShouldReturnItWithoutConsuming()
    {
        // Arrange
        var token = Token(purpose: UserTokenPurpose.InactivityReminderOptOut);
        _tokens.GetByHashAsync(UserTokenService.Hash("token-claro")).Returns(token);

        // Act
        var result = await _service.ValidateReusableAsync("token-claro", UserTokenPurpose.InactivityReminderOptOut);

        // Assert
        Assert.Same(token, result);
        await _tokens.DidNotReceive().TryConsumeAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ValidateReusableAsync_UsedTwice_ShouldStillBeValid()
    {
        // Arrange
        _tokens.GetByHashAsync(UserTokenService.Hash("token-claro"))
            .Returns(Token(purpose: UserTokenPurpose.InactivityReminderOptOut));

        // Act
        await _service.ValidateReusableAsync("token-claro", UserTokenPurpose.InactivityReminderOptOut);
        var second = await _service.ValidateReusableAsync("token-claro", UserTokenPurpose.InactivityReminderOptOut);

        // Assert
        Assert.NotNull(second);
    }

    [Fact]
    public async Task ValidateReusableAsync_WithExpiredToken_ShouldThrowExpired()
    {
        // Arrange — vence exatamente agora
        _tokens.GetByHashAsync(UserTokenService.Hash("token-claro"))
            .Returns(Token(expiresAt: Now, purpose: UserTokenPurpose.InactivityReminderOptOut));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            _service.ValidateReusableAsync("token-claro", UserTokenPurpose.InactivityReminderOptOut));
        Assert.Equal(UserTokenException.ExpiredCode, ex.Code);
    }

    [Fact]
    public async Task ValidateReusableAsync_WithInvalidatedToken_ShouldThrowInvalid()
    {
        // Arrange
        _tokens.GetByHashAsync(UserTokenService.Hash("token-claro"))
            .Returns(Token(invalidatedAt: Now.AddDays(-1), purpose: UserTokenPurpose.InactivityReminderOptOut));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            _service.ValidateReusableAsync("token-claro", UserTokenPurpose.InactivityReminderOptOut));
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Theory]
    [InlineData(UserTokenPurpose.EmailConfirmation)]
    [InlineData(UserTokenPurpose.PasswordReset)]
    public async Task ValidateReusableAsync_WithTokenOfAnotherPurpose_ShouldThrowInvalid(UserTokenPurpose otherPurpose)
    {
        // Arrange — link de confirmação ou recuperação usado no lugar do de desativação
        _tokens.GetByHashAsync(UserTokenService.Hash("token-claro")).Returns(Token(purpose: otherPurpose));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            _service.ValidateReusableAsync("token-claro", UserTokenPurpose.InactivityReminderOptOut));
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    [Theory]
    [InlineData("desconhecido")]
    [InlineData("")]
    public async Task ValidateReusableAsync_WithUnknownOrEmptyToken_ShouldThrowInvalid(string rawToken)
    {
        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            _service.ValidateReusableAsync(rawToken, UserTokenPurpose.InactivityReminderOptOut));
        Assert.Equal(UserTokenException.InvalidCode, ex.Code);
    }

    private static UserToken Token(
        DateTime? expiresAt = null,
        DateTime? usedAt = null,
        DateTime? invalidatedAt = null,
        UserTokenPurpose purpose = UserTokenPurpose.EmailConfirmation) => new()
    {
        Id = "6650a1b2c3d4e5f6a7b8c9d1",
        UserId = UserId,
        Purpose = purpose,
        TokenHash = UserTokenService.Hash("token-claro"),
        Email = Email,
        ExpiresAt = expiresAt ?? Now.AddDays(1),
        UsedAt = usedAt,
        InvalidatedAt = invalidatedAt,
        CreatedAt = Now.AddDays(-6),
    };
}
