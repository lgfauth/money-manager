using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class UserPresenceServiceTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string DesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    private const string AndroidUserAgent =
        "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";

    // 07/12/2026 15:00 UTC = 12:00 em Brasília
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserPresenceRepository _repository = Substitute.For<IUserPresenceRepository>();
    private readonly ILogger<UserPresenceService> _logger = Substitute.For<ILogger<UserPresenceService>>();

    public UserPresenceServiceTests()
    {
        _unitOfWork.UserPresences.Returns(_repository);
    }

    [Fact]
    public async Task RecordLoginAsync_ShouldRecordLoginWithUtcTimeBrazilDayAndPlatform()
    {
        // Arrange
        var service = CreateService(Now);

        // Act
        await service.RecordLoginAsync(UserId, DesktopUserAgent);

        // Assert — só o upsert de login, sem ler o documento antes
        await _repository.Received(1).RecordLoginAsync(UserId, Now.UtcDateTime, "2026-12-07", UserPlatform.Desktop);
        await _repository.DidNotReceiveWithAnyArgs().RecordSessionRefreshAsync(default!, default, default!, default);
        await _repository.DidNotReceiveWithAnyArgs().GetByUserIdAsync(default!);
    }

    [Fact]
    public async Task RecordSessionRefreshAsync_ShouldRecordRefreshWithoutCountingLogin()
    {
        // Arrange
        var service = CreateService(Now);

        // Act
        await service.RecordSessionRefreshAsync(UserId, AndroidUserAgent);

        // Assert
        await _repository.Received(1).RecordSessionRefreshAsync(UserId, Now.UtcDateTime, "2026-12-07", UserPlatform.Mobile);
        await _repository.DidNotReceiveWithAnyArgs().RecordLoginAsync(default!, default, default!, default);
    }

    [Fact]
    public async Task RecordLoginAsync_At11PmAnd1AmInBrazilOnSameUtcDay_ShouldUseTwoDifferentDays()
    {
        // Arrange — 07/12 23:00 e 08/12 01:00 em Brasília são 08/12 02:00 e 04:00 UTC (mesmo dia UTC)
        var lateNight = new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero);
        var earlyMorning = new DateTimeOffset(2026, 12, 8, 4, 0, 0, TimeSpan.Zero);

        // Act
        await CreateService(lateNight).RecordLoginAsync(UserId, DesktopUserAgent);
        await CreateService(earlyMorning).RecordLoginAsync(UserId, DesktopUserAgent);

        // Assert
        await _repository.Received(1).RecordLoginAsync(UserId, lateNight.UtcDateTime, "2026-12-07", UserPlatform.Desktop);
        await _repository.Received(1).RecordLoginAsync(UserId, earlyMorning.UtcDateTime, "2026-12-08", UserPlatform.Desktop);
    }

    [Fact]
    public async Task RecordLoginAsync_TwiceOnSameBrazilDay_ShouldUseTheSameDay()
    {
        // Arrange — 08:00 e 20:00 em Brasília do mesmo dia
        var morning = new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero);
        var evening = new DateTimeOffset(2026, 12, 7, 23, 0, 0, TimeSpan.Zero);

        // Act
        await CreateService(morning).RecordLoginAsync(UserId, DesktopUserAgent);
        await CreateService(evening).RecordLoginAsync(UserId, DesktopUserAgent);

        // Assert
        await _repository.Received(2).RecordLoginAsync(UserId, Arg.Any<DateTime>(), "2026-12-07", UserPlatform.Desktop);
    }

    [Fact]
    public async Task RecordLoginAsync_WhenRepositoryThrows_ShouldNotPropagateAndShouldLogWarningWithIdAndErrorTypeOnly()
    {
        // Arrange
        _repository.RecordLoginAsync(default!, default, default!, default)
            .ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("dup key { email: \"pessoa@exemplo.com\" }")));
        var service = CreateService(Now);

        // Act
        var exception = await Record.ExceptionAsync(() => service.RecordLoginAsync(UserId, DesktopUserAgent));

        // Assert
        Assert.Null(exception);
        var warning = Assert.Single(WarningLogs());
        var message = warning.GetArguments()[2]!.ToString()!;
        Assert.Contains(UserId, message);
        Assert.Contains(nameof(InvalidOperationException), message);
        Assert.DoesNotContain("pessoa@exemplo.com", message);
        Assert.Null(warning.GetArguments()[3]);
    }

    [Fact]
    public async Task RecordSessionRefreshAsync_WhenRepositoryThrows_ShouldNotPropagate()
    {
        // Arrange
        _repository.RecordSessionRefreshAsync(default!, default, default!, default)
            .ThrowsAsyncForAnyArgs(new TimeoutException());
        var service = CreateService(Now);

        // Act
        var exception = await Record.ExceptionAsync(() => service.RecordSessionRefreshAsync(UserId, null));

        // Assert
        Assert.Null(exception);
        Assert.Single(WarningLogs());
    }

    [Theory]
    [InlineData(AndroidUserAgent, UserPlatform.Mobile)]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1", UserPlatform.Mobile)]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1", UserPlatform.Mobile)]
    [InlineData(DesktopUserAgent, UserPlatform.Desktop)]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15", UserPlatform.Desktop)]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0", UserPlatform.Desktop)]
    [InlineData("curl/8.5.0", UserPlatform.Unknown)]
    [InlineData("", UserPlatform.Unknown)]
    [InlineData("   ", UserPlatform.Unknown)]
    [InlineData(null, UserPlatform.Unknown)]
    public void DetectPlatform_ShouldClassifyByUserAgent(string? userAgent, UserPlatform expected)
    {
        // Act
        var platform = UserPresenceService.DetectPlatform(userAgent);

        // Assert
        Assert.Equal(expected, platform);
    }

    private UserPresenceService CreateService(DateTimeOffset now)
        => new(_unitOfWork, new FixedTimeProvider(now), _logger);

    private IEnumerable<NSubstitute.Core.ICall> WarningLogs()
        => _logger.ReceivedCalls().Where(c =>
            c.GetMethodInfo().Name == nameof(ILogger.Log)
            && c.GetArguments()[0] is LogLevel.Warning);
}
