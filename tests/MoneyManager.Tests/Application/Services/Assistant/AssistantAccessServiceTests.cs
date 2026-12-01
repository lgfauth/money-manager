using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantAccessServiceTests
{
    private const string UserId = "user-a";
    private const string ConsentVersion = "2026-12";

    // 01/12/2026 12:00 em Brasília (UTC-3)
    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTime DayStartUtc = new(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime DayEndUtc = new(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantMessageRepository _messages = Substitute.For<IAssistantMessageRepository>();
    private readonly IAssistantSettingsRepository _settings = Substitute.For<IAssistantSettingsRepository>();
    private readonly IRepository<UserSettings> _userSettings = Substitute.For<IRepository<UserSettings>>();
    private readonly ISubscriptionService _subscriptions = Substitute.For<ISubscriptionService>();
    private readonly AssistantOptions _options = new() { TimeoutSeconds = 30, ConsentVersion = ConsentVersion };

    private readonly AssistantSettings _enabled = new()
    {
        Enabled = true,
        Model = "claude-haiku-5-5",
        DailyQuota = 5,
        MonthlyCostCapUsd = 10m
    };

    public AssistantAccessServiceTests()
    {
        _unitOfWork.AssistantMessages.Returns(_messages);
        _unitOfWork.AssistantSettings.Returns(_settings);
        _unitOfWork.UserSettings.Returns(_userSettings);

        _settings.GetAsync().Returns(_enabled);
        _userSettings.GetByUserIdAsync(UserId).Returns([ConsentedSettings()]);
    }

    private AssistantAccessService CreateService(DateTimeOffset? now = null) => new(
        _unitOfWork,
        _subscriptions,
        _options,
        new FixedTimeProvider(now ?? Noon),
        NullLogger<AssistantAccessService>.Instance);

    private static UserSettings ConsentedSettings(string version = ConsentVersion) => new()
    {
        UserId = UserId,
        AssistantConsentAcceptedAt = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc),
        AssistantConsentVersion = version
    };

    private void QuestionsToday(long count)
        => _messages.CountUserQuestionsAsync(UserId, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<IReadOnlyCollection<AssistantMessageStatus>>())
            .Returns(count);

    private void MonthCost(decimal cost)
        => _messages.SumCostUsdAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns(cost);

    // --- Cota diária ---

    [Fact]
    public async Task EnsureCanAskAsync_WithQuotaLeft_ShouldAllow()
    {
        // Arrange
        QuestionsToday(4);

        // Act & Assert
        await CreateService().EnsureCanAskAsync(UserId, _enabled);
    }

    [Fact]
    public async Task EnsureCanAskAsync_OnSixthQuestionOfTheDay_ShouldRefuseWithRenewalTime()
    {
        // Arrange
        QuestionsToday(5);

        // Act
        var ex = await Assert.ThrowsAsync<AssistantQuotaExceededException>(() => CreateService().EnsureCanAskAsync(UserId, _enabled));

        // Assert: renova à meia-noite de Brasília (03:00 UTC)
        Assert.Equal(5, ex.DailyQuota);
        Assert.Equal(DayEndUtc, ex.ResetsAtUtc);
        Assert.Equal("Você já usou as 5 perguntas de hoje. A cota renova em 02/12/2026 às 00h00 (horário de Brasília).", ex.Message);
    }

    [Fact]
    public async Task EnsureCanAskAsync_ShouldCountOnlyStatusesThatConsumeQuotaInBrazilDay()
    {
        // Arrange
        QuestionsToday(0);

        // Act
        await CreateService().EnsureCanAskAsync(UserId, _enabled);

        // Assert: erro e timeout não consomem cota
        await _messages.Received(1).CountUserQuestionsAsync(
            UserId,
            DayStartUtc,
            DayEndUtc,
            Arg.Is<IReadOnlyCollection<AssistantMessageStatus>>(statuses =>
                statuses.Count == 3
                && statuses.Contains(AssistantMessageStatus.Processing)
                && statuses.Contains(AssistantMessageStatus.Ok)
                && statuses.Contains(AssistantMessageStatus.Refused)
                && !statuses.Contains(AssistantMessageStatus.Error)
                && !statuses.Contains(AssistantMessageStatus.Timeout)));
    }

    [Fact]
    public async Task EnsureCanAskAsync_At2359And0001InBrazil_ShouldCountDifferentDays()
    {
        // Arrange: 23:59 de 01/12 e 00:01 de 02/12 em Brasília
        var beforeMidnight = new DateTimeOffset(2026, 12, 2, 2, 59, 0, TimeSpan.Zero);
        var afterMidnight = new DateTimeOffset(2026, 12, 2, 3, 1, 0, TimeSpan.Zero);
        QuestionsToday(0);

        // Act
        await CreateService(beforeMidnight).EnsureCanAskAsync(UserId, _enabled);
        await CreateService(afterMidnight).EnsureCanAskAsync(UserId, _enabled);

        // Assert
        await _messages.Received(1).CountUserQuestionsAsync(UserId, DayStartUtc, DayEndUtc, Arg.Any<IReadOnlyCollection<AssistantMessageStatus>>());
        await _messages.Received(1).CountUserQuestionsAsync(
            UserId, DayEndUtc, DayEndUtc.AddDays(1), Arg.Any<IReadOnlyCollection<AssistantMessageStatus>>());
    }

    [Fact]
    public async Task EnsureCanAskAsync_ShouldUseQuotaFromCurrentSettings()
    {
        // Arrange: o operador baixou a cota para 2
        QuestionsToday(2);
        var settings = new AssistantSettings { Enabled = true, Model = "m", DailyQuota = 2, MonthlyCostCapUsd = 10m };

        // Act
        var ex = await Assert.ThrowsAsync<AssistantQuotaExceededException>(() => CreateService().EnsureCanAskAsync(UserId, settings));

        // Assert
        Assert.StartsWith("Você já usou as 2 perguntas de hoje.", ex.Message);
    }

    // --- Pergunta presa em Processing ---

    [Fact]
    public async Task EnsureCanAskAsync_ShouldReleaseStaleProcessingBeforeCountingQuota()
    {
        // Arrange
        QuestionsToday(0);

        // Act
        await CreateService().EnsureCanAskAsync(UserId, _enabled);

        // Assert: presa há mais que o dobro do tempo limite (2 × 30 s) vira erro antes da contagem
        Received.InOrder(() =>
        {
            _messages.ReleaseStaleQuestionsAsync(UserId, Noon.UtcDateTime.AddSeconds(-60), AssistantService.ErrorCodes.StaleProcessing, Noon.UtcDateTime);
            _messages.CountUserQuestionsAsync(UserId, DayStartUtc, DayEndUtc, Arg.Any<IReadOnlyCollection<AssistantMessageStatus>>());
        });
    }

    // --- Teto de custo mensal ---

    [Fact]
    public async Task EnsureCanAskAsync_WhenMonthCostReachesCap_ShouldRefuseBeforeQuota()
    {
        // Arrange
        MonthCost(10m);

        // Act & Assert
        await Assert.ThrowsAsync<AssistantCostCapReachedException>(() => CreateService().EnsureCanAskAsync(UserId, _enabled));
        await _messages.DidNotReceiveWithAnyArgs().CountUserQuestionsAsync(default!, default, default, default!);
    }

    [Fact]
    public async Task EnsureCanAskAsync_WhenMonthCostIsBelowCap_ShouldAllow()
    {
        // Arrange
        MonthCost(9.9999m);

        // Act & Assert
        await CreateService().EnsureCanAskAsync(UserId, _enabled);
    }

    [Fact]
    public async Task EnsureCanAskAsync_ShouldSumCostOfBrazilMonth()
    {
        // Act
        await CreateService().EnsureCanAskAsync(UserId, _enabled);

        // Assert: dezembro de Brasília = 01/12 03:00 UTC até 01/01 03:00 UTC
        await _messages.Received(1).SumCostUsdAsync(
            new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 1, 1, 3, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task EnsureCanAskAsync_OnMonthTurnInBrazil_ShouldUseNewMonthCost()
    {
        // Arrange: 30/11 23:00 em Brasília ainda é novembro; 01/12 00:30 já é dezembro
        var novemberNight = new DateTimeOffset(2026, 12, 1, 2, 0, 0, TimeSpan.Zero);
        var decemberStart = new DateTimeOffset(2026, 12, 1, 3, 30, 0, TimeSpan.Zero);
        var november = (new DateTime(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc));
        _messages.SumCostUsdAsync(november.Item1, november.Item2).Returns(10m);

        // Act & Assert: novembro bateu o teto; dezembro começa do zero
        await Assert.ThrowsAsync<AssistantCostCapReachedException>(() => CreateService(novemberNight).EnsureCanAskAsync(UserId, _enabled));
        await CreateService(decemberStart).EnsureCanAskAsync(UserId, _enabled);
    }

    // --- Consentimento ---

    [Fact]
    public async Task EnsureCanAskAsync_WithoutUserSettings_ShouldRequireConsent()
    {
        // Arrange
        _userSettings.GetByUserIdAsync(UserId).Returns([]);

        // Act & Assert
        await Assert.ThrowsAsync<AssistantConsentRequiredException>(() => CreateService().EnsureCanAskAsync(UserId, _enabled));
    }

    [Fact]
    public async Task EnsureCanAskAsync_WithOldConsentVersion_ShouldRequireConsentAgain()
    {
        // Arrange
        _userSettings.GetByUserIdAsync(UserId).Returns([ConsentedSettings("2026-01")]);

        // Act & Assert
        await Assert.ThrowsAsync<AssistantConsentRequiredException>(() => CreateService().EnsureCanAskAsync(UserId, _enabled));
        await _messages.DidNotReceiveWithAnyArgs().CountUserQuestionsAsync(default!, default, default, default!);
    }

    [Fact]
    public async Task EnsureCanAskAsync_WithSettingsButNoConsent_ShouldRequireConsent()
    {
        // Arrange
        _userSettings.GetByUserIdAsync(UserId).Returns([new UserSettings { UserId = UserId }]);

        // Act & Assert
        await Assert.ThrowsAsync<AssistantConsentRequiredException>(() => CreateService().EnsureCanAskAsync(UserId, _enabled));
    }

    [Fact]
    public async Task AcceptConsentAsync_ThenEnsureCanAsk_ShouldAllowQuestion()
    {
        // Arrange: sem configurações; o aceite cria o documento com o consentimento
        var stored = new List<UserSettings>();
        _userSettings.GetByUserIdAsync(UserId).Returns(_ => stored.ToList());
        _userSettings.AddAsync(Arg.Any<UserSettings>()).Returns(call =>
        {
            stored.Add(call.Arg<UserSettings>());
            return call.Arg<UserSettings>();
        });
        var service = CreateService();
        await Assert.ThrowsAsync<AssistantConsentRequiredException>(() => service.EnsureCanAskAsync(UserId, _enabled));

        // Act
        var status = await service.AcceptConsentAsync(UserId, new AssistantConsentRequestDto { Version = ConsentVersion });

        // Assert
        await service.EnsureCanAskAsync(UserId, _enabled);
        var created = Assert.Single(stored);
        Assert.Equal(UserId, created.UserId);
        Assert.Equal(ConsentVersion, created.AssistantConsentVersion);
        Assert.Equal(Noon.UtcDateTime, created.AssistantConsentAcceptedAt);
        Assert.True(status.ConsentAccepted);
        Assert.Equal(Noon.UtcDateTime, status.ConsentAcceptedAt);
    }

    [Fact]
    public async Task AcceptConsentAsync_WithOldConsent_ShouldUpdateExistingSettings()
    {
        // Arrange
        var existing = ConsentedSettings("2026-01");
        existing.Currency = "USD";
        _userSettings.GetByUserIdAsync(UserId).Returns([existing]);

        // Act
        await CreateService().AcceptConsentAsync(UserId, new AssistantConsentRequestDto { Version = ConsentVersion });

        // Assert: só o consentimento muda; as preferências do usuário ficam
        await _userSettings.Received(1).UpdateAsync(Arg.Is<UserSettings>(s =>
            s == existing
            && s.AssistantConsentVersion == ConsentVersion
            && s.AssistantConsentAcceptedAt == Noon.UtcDateTime
            && s.Currency == "USD"));
        await _userSettings.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Fact]
    public async Task AcceptConsentAsync_WhenAlreadyAccepted_ShouldKeepFirstAcceptanceDate()
    {
        // Arrange
        var existing = ConsentedSettings();
        var firstAcceptance = existing.AssistantConsentAcceptedAt;
        _userSettings.GetByUserIdAsync(UserId).Returns([existing]);

        // Act
        var status = await CreateService().AcceptConsentAsync(UserId, new AssistantConsentRequestDto { Version = ConsentVersion });

        // Assert
        await _userSettings.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
        Assert.Equal(firstAcceptance, status.ConsentAcceptedAt);
    }

    [Theory]
    [InlineData("2026-01")]
    [InlineData("2026-12-x")]
    public async Task AcceptConsentAsync_WithVersionOtherThanCurrent_ShouldRefuseWithoutSaving(string version)
    {
        // Act
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService().AcceptConsentAsync(UserId, new AssistantConsentRequestDto { Version = version }));

        // Assert
        Assert.Equal(AssistantAccessService.OutdatedConsentMessage, ex.Message);
        await _userSettings.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _userSettings.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task AcceptConsentAsync_WithoutPremium_ShouldThrowWithoutSaving()
    {
        // Arrange
        _subscriptions.EnsurePremiumAccessAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(
            () => CreateService().AcceptConsentAsync(UserId, new AssistantConsentRequestDto { Version = ConsentVersion }));
        await _userSettings.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _userSettings.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    // --- GET /quota ---

    [Fact]
    public async Task GetStatusAsync_ShouldReturnQuotaAvailabilityAndConsent()
    {
        // Arrange
        QuestionsToday(2);
        MonthCost(1.5m);

        // Act
        var status = await CreateService().GetStatusAsync(UserId);

        // Assert
        Assert.Equal(5, status.DailyQuota);
        Assert.Equal(2, status.Used);
        Assert.Equal(3, status.Remaining);
        Assert.Equal(DayEndUtc, status.ResetsAt);
        Assert.True(status.IsAvailable);
        Assert.Null(status.UnavailableReason);
        Assert.True(status.ConsentAccepted);
        Assert.Equal(ConsentVersion, status.ConsentVersion);
        Assert.NotNull(status.ConsentAcceptedAt);
    }

    [Fact]
    public async Task GetStatusAsync_WhenQuotaIsOverUsed_ShouldNotReturnNegativeRemaining()
    {
        // Arrange: o operador baixou a cota depois das perguntas do dia
        QuestionsToday(7);

        // Act
        var status = await CreateService().GetStatusAsync(UserId);

        // Assert
        Assert.Equal(7, status.Used);
        Assert.Equal(0, status.Remaining);
    }

    [Fact]
    public async Task GetStatusAsync_WhenDisabled_ShouldReportDisabled()
    {
        // Arrange
        _settings.GetAsync().Returns(new AssistantSettings { Enabled = false, DailyQuota = 5, MonthlyCostCapUsd = 10m });

        // Act
        var status = await CreateService().GetStatusAsync(UserId);

        // Assert
        Assert.False(status.IsAvailable);
        Assert.Equal(AssistantAccessService.DisabledReason, status.UnavailableReason);
    }

    [Fact]
    public async Task GetStatusAsync_WithoutSettings_ShouldReportDisabledWithZeroQuota()
    {
        // Arrange
        _settings.GetAsync().Returns((AssistantSettings?)null);

        // Act
        var status = await CreateService().GetStatusAsync(UserId);

        // Assert
        Assert.False(status.IsAvailable);
        Assert.Equal(AssistantAccessService.DisabledReason, status.UnavailableReason);
        Assert.Equal(0, status.DailyQuota);
    }

    [Fact]
    public async Task GetStatusAsync_WhenCostCapReached_ShouldReportCostCap()
    {
        // Arrange
        MonthCost(12m);

        // Act
        var status = await CreateService().GetStatusAsync(UserId);

        // Assert
        Assert.False(status.IsAvailable);
        Assert.Equal(AssistantAccessService.CostCapReachedReason, status.UnavailableReason);
    }

    [Fact]
    public async Task GetStatusAsync_WithOldConsent_ShouldReportConsentPendingWithCurrentVersion()
    {
        // Arrange
        _userSettings.GetByUserIdAsync(UserId).Returns([ConsentedSettings("2026-01")]);

        // Act
        var status = await CreateService().GetStatusAsync(UserId);

        // Assert
        Assert.False(status.ConsentAccepted);
        Assert.Null(status.ConsentAcceptedAt);
        Assert.Equal(ConsentVersion, status.ConsentVersion);
    }

    [Fact]
    public async Task GetStatusAsync_WithoutPremium_ShouldThrow()
    {
        // Arrange
        _subscriptions.EnsurePremiumAccessAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => CreateService().GetStatusAsync(UserId));
    }
}
