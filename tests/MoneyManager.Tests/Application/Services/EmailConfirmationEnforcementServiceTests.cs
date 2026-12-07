using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class EmailConfirmationEnforcementServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly MutableClock _clock = new(new DateTimeOffset(Now));
    private readonly MemoryCache _cache;
    private readonly ListLogger _logger = new();
    private readonly EmailConfirmationEnforcementOptions _options = new() { EnforceAfterDeadline = true };
    private readonly EmailConfirmationEnforcementService _service;

    public EmailConfirmationEnforcementServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        // O cache usa o mesmo relógio do serviço, para a expiração de 60 s ser testável
        _cache = new MemoryCache(new MemoryCacheOptions { Clock = _clock });
        _service = new EmailConfirmationEnforcementService(_unitOfWork, _cache, _options, _clock, _logger);
    }

    // --- Decisão ---

    [Fact]
    public async Task IsBlockedAsync_NewUserPastDeadlineAndUnconfirmed_ShouldBlock()
    {
        // Arrange
        SetupUser(deadline: Now.AddMinutes(-1));

        // Act
        var blocked = await _service.IsBlockedAsync(UserId);

        // Assert
        Assert.True(blocked);
    }

    [Fact]
    public async Task IsBlockedAsync_AtTheExactDeadline_ShouldBlock()
    {
        // Arrange
        SetupUser(deadline: Now);

        // Act & Assert
        Assert.True(await _service.IsBlockedAsync(UserId));
    }

    [Fact]
    public async Task IsBlockedAsync_NewUserWithinDeadline_ShouldNotBlock()
    {
        // Arrange
        SetupUser(deadline: Now.AddDays(3));

        // Act & Assert
        Assert.False(await _service.IsBlockedAsync(UserId));
    }

    [Fact]
    public async Task IsBlockedAsync_ConfirmedUserPastDeadline_ShouldNotBlock()
    {
        // Arrange
        SetupUser(deadline: Now.AddDays(-3), confirmedAt: Now.AddDays(-5));

        // Act & Assert
        Assert.False(await _service.IsBlockedAsync(UserId));
    }

    [Fact]
    public async Task IsBlockedAsync_LegacyUserWithoutDeadline_ShouldNeverBlock()
    {
        // Arrange
        SetupUser(deadline: null);

        // Act & Assert
        Assert.False(await _service.IsBlockedAsync(UserId));
    }

    [Fact]
    public async Task IsBlockedAsync_DeletedOrMissingUser_ShouldNotBlock()
    {
        // Arrange
        SetupUser(deadline: Now.AddDays(-1), isDeleted: true);
        _users.GetByIdAsync("outro").Returns((User?)null);

        // Act & Assert
        Assert.False(await _service.IsBlockedAsync(UserId));
        Assert.False(await _service.IsBlockedAsync("outro"));
    }

    [Fact]
    public async Task IsBlockedAsync_WithSwitchOff_ShouldNotBlockNorQueryTheUser()
    {
        // Arrange
        _options.EnforceAfterDeadline = false;
        SetupUser(deadline: Now.AddDays(-1));

        // Act
        var blocked = await _service.IsBlockedAsync(UserId);

        // Assert
        Assert.False(_service.IsEnabled);
        Assert.False(blocked);
        await _users.DidNotReceiveWithAnyArgs().GetByIdAsync(default!);
    }

    [Fact]
    public async Task IsBlockedAsync_WithoutUserId_ShouldNotBlockNorQuery()
    {
        // Act & Assert
        Assert.False(await _service.IsBlockedAsync(string.Empty));
        await _users.DidNotReceiveWithAnyArgs().GetByIdAsync(default!);
    }

    // --- Cache ---

    [Fact]
    public async Task IsBlockedAsync_WithinOneMinute_ShouldQueryTheUserOnlyOnce()
    {
        // Arrange
        SetupUser(deadline: Now.AddDays(-1));

        // Act
        await _service.IsBlockedAsync(UserId);
        _clock.Advance(TimeSpan.FromSeconds(59));
        await _service.IsBlockedAsync(UserId);
        await _service.IsBlockedAsync(UserId);

        // Assert
        await _users.Received(1).GetByIdAsync(UserId);
    }

    [Fact]
    public async Task IsBlockedAsync_AfterTheCacheExpires_ShouldQueryAgainAndSeeTheChange()
    {
        // Arrange
        var user = SetupUser(deadline: Now.AddDays(-1));
        Assert.True(await _service.IsBlockedAsync(UserId));
        user.EmailConfirmedAt = Now; // confirmado em outra instância, sem remover o cache desta

        // Act
        _clock.Advance(TimeSpan.FromSeconds(61));
        var blocked = await _service.IsBlockedAsync(UserId);

        // Assert
        Assert.False(blocked);
        await _users.Received(2).GetByIdAsync(UserId);
    }

    [Fact]
    public async Task IsBlockedAsync_WhenDeadlinePassesWhileCached_ShouldStartBlockingWithoutNewQuery()
    {
        // Arrange: o cache guarda o prazo, não a decisão
        SetupUser(deadline: Now.AddSeconds(30));
        Assert.False(await _service.IsBlockedAsync(UserId));

        // Act
        _clock.Advance(TimeSpan.FromSeconds(31));
        var blocked = await _service.IsBlockedAsync(UserId);

        // Assert
        Assert.True(blocked);
        await _users.Received(1).GetByIdAsync(UserId);
    }

    [Fact]
    public async Task Forget_AfterConfirmation_ShouldUnblockOnTheNextRequest()
    {
        // Arrange
        var user = SetupUser(deadline: Now.AddDays(-1));
        Assert.True(await _service.IsBlockedAsync(UserId));
        user.EmailConfirmedAt = Now;

        // Act
        _service.Forget(UserId);
        var blocked = await _service.IsBlockedAsync(UserId);

        // Assert
        Assert.False(blocked);
        await _users.Received(2).GetByIdAsync(UserId);
    }

    [Fact]
    public void Forget_WithoutUserIdOrEntry_ShouldNotThrow()
    {
        // Act & Assert
        _service.Forget(string.Empty);
        _service.Forget(UserId);
    }

    [Fact]
    public async Task IsBlockedAsync_WhenTheQueryFails_ShouldNotBlockNorCacheAndLogOnlyTheUserId()
    {
        // Arrange
        _users.GetByIdAsync(UserId).Throws(new TimeoutException("mongo fora"));

        // Act
        var first = await _service.IsBlockedAsync(UserId);
        var second = await _service.IsBlockedAsync(UserId);

        // Assert
        Assert.False(first);
        Assert.False(second);
        await _users.Received(2).GetByIdAsync(UserId);
        Assert.Contains(_logger.Warnings, w => w.Contains(UserId) && w.Contains(nameof(TimeoutException)));
    }

    private User SetupUser(DateTime? deadline, DateTime? confirmedAt = null, bool isDeleted = false)
    {
        var user = new User
        {
            Id = UserId,
            Name = "Ana",
            Email = "ana@exemplo.com",
            EmailConfirmationDeadline = deadline,
            EmailConfirmedAt = confirmedAt,
            IsDeleted = isDeleted,
        };
        _users.GetByIdAsync(UserId).Returns(user);
        return user;
    }

    /// <summary>Relógio ajustável, para o serviço e para o MemoryCache.</summary>
    private sealed class MutableClock(DateTimeOffset now) : TimeProvider, ISystemClock
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public DateTimeOffset UtcNow => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class ListLogger : ILogger<EmailConfirmationEnforcementService>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }
}
