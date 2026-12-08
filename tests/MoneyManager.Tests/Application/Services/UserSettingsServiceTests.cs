using NSubstitute;
using Xunit;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Tests.Application.Services;

public class UserSettingsServiceTests
{
    private readonly IUnitOfWork _unitOfWorkMock;
    private readonly IUserSettingsService _userSettingsService;

    public UserSettingsServiceTests()
    {
        _unitOfWorkMock = Substitute.For<IUnitOfWork>();
        _userSettingsService = new UserSettingsService(_unitOfWorkMock);
    }

    [Fact]
    public async Task GetSettingsAsync_WithExistingSettings_ShouldReturnSettings()
    {
        // Arrange
        var userId = "user123";
        var settings = new UserSettings
        {
            Id = "settings123",
            UserId = userId,
            Currency = "BRL",
            DateFormat = "dd/MM/yyyy",
            Theme = "dark"
        };

        var settingsList = new List<UserSettings> { settings };
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(settingsList);
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.GetSettingsAsync(userId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(userId, result.UserId);
        Assert.Equal("BRL", result.Currency);
    }

    [Fact]
    public async Task GetSettingsAsync_WithoutSettings_ShouldCreateDefault()
    {
        // Arrange
        var userId = "user123";
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(new List<UserSettings>());
        settingsRepo.AddAsync(Arg.Any<UserSettings>()).Returns(x => x.Arg<UserSettings>());
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.GetSettingsAsync(userId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(userId, result.UserId);
        Assert.Equal("BRL", result.Currency);
        await settingsRepo.Received(1).AddAsync(Arg.Any<UserSettings>());
    }

    [Fact]
    public async Task GetOrCreateSettingsAsync_ShouldCreateDefaultSettings()
    {
        // Arrange
        var userId = "user123";
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(new List<UserSettings>());
        settingsRepo.AddAsync(Arg.Any<UserSettings>()).Returns(x => x.Arg<UserSettings>());
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.GetOrCreateSettingsAsync(userId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("BRL", result.Currency);
        Assert.Equal("dd/MM/yyyy", result.DateFormat);
        Assert.Equal(1, result.MonthClosingDay);
        Assert.Equal("auto", result.Theme);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ShouldUpdateAllSettings()
    {
        // Arrange
        var userId = "user123";
        var existingSettings = new UserSettings
        {
            Id = "settings123",
            UserId = userId,
            Currency = "BRL",
            DateFormat = "dd/MM/yyyy"
        };

        var updatedSettings = new UserSettings
        {
            Currency = "USD",
            DateFormat = "MM/dd/yyyy",
            MonthClosingDay = 5,
            DefaultBudget = 5000m,
            Theme = "light",
            PrimaryColor = "#ff0000"
        };

        var settingsList = new List<UserSettings> { existingSettings };
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(settingsList);
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.UpdateSettingsAsync(userId, updatedSettings);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("USD", result.Currency);
        Assert.Equal("MM/dd/yyyy", result.DateFormat);
        Assert.Equal(5, result.MonthClosingDay);
        Assert.Equal(5000m, result.DefaultBudget);
        Assert.Equal("light", result.Theme);
        await settingsRepo.Received(1).UpdateAsync(Arg.Any<UserSettings>());
    }

    [Fact]
    public async Task UpdateSettingsAsync_ShouldPreserveUserId()
    {
        // Arrange
        var userId = "user123";
        var existingSettings = new UserSettings
        {
            Id = "settings123",
            UserId = userId,
            Currency = "BRL"
        };

        var updatedSettings = new UserSettings
        {
            UserId = "differentUser", // This should not override
            Currency = "USD"
        };

        var settingsList = new List<UserSettings> { existingSettings };
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(settingsList);
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.UpdateSettingsAsync(userId, updatedSettings);

        // Assert
        Assert.Equal(userId, result.UserId);
    }

    [Fact]
    public async Task GetSettingsAsync_WithMultipleUsers_ShouldReturnCorrectSettings()
    {
        // Arrange
        var userId = "user123";
        var settings1 = new UserSettings
        {
            UserId = userId,
            Currency = "BRL"
        };
        var settings2 = new UserSettings
        {
            UserId = "other",
            Currency = "USD"
        };

        var settingsList = new List<UserSettings> { settings1, settings2 };
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(settingsList);
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.GetSettingsAsync(userId);

        // Assert
        Assert.Equal(userId, result.UserId);
        Assert.Equal("BRL", result.Currency);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ShouldNotChangeInactivityRemindersPreference()
    {
        // Arrange: o Web envia o objeto parcial, sem a preferência de lembretes
        var userId = "user123";
        var disabledAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var existingSettings = new UserSettings
        {
            Id = "settings123",
            UserId = userId,
            InactivityRemindersDisabledAt = disabledAt
        };
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.GetAllAsync().Returns(new List<UserSettings> { existingSettings });
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.UpdateSettingsAsync(userId, new UserSettings { Currency = "USD" });

        // Assert
        Assert.Equal(disabledAt, result.InactivityRemindersDisabledAt);
    }

    [Fact]
    public async Task SetInactivityRemindersAsync_WhenDisabling_ShouldDisableAtomicallyAndReturnDate()
    {
        // Arrange
        var userId = "user123";
        var disabledAt = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.DisableInactivityRemindersAsync(userId, Arg.Any<DateTime>())
            .Returns(new UserSettings { UserId = userId, InactivityRemindersDisabledAt = disabledAt });
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.SetInactivityRemindersAsync(userId, enabled: false);

        // Assert
        Assert.False(result.Enabled);
        Assert.Equal(disabledAt, result.DisabledAt);
        await settingsRepo.DidNotReceive().EnableInactivityRemindersAsync(Arg.Any<string>(), Arg.Any<DateTime>());
        await settingsRepo.DidNotReceive().UpdateAsync(Arg.Any<UserSettings>());
    }

    [Fact]
    public async Task SetInactivityRemindersAsync_WhenAlreadyDisabled_ShouldKeepOriginalDateFromRepository()
    {
        // Arrange: o repositório mantém a data original da primeira desativação
        var userId = "user123";
        var originalDate = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.DisableInactivityRemindersAsync(userId, Arg.Any<DateTime>())
            .Returns(new UserSettings { UserId = userId, InactivityRemindersDisabledAt = originalDate });
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.SetInactivityRemindersAsync(userId, enabled: false);

        // Assert
        Assert.Equal(originalDate, result.DisabledAt);
    }

    [Fact]
    public async Task SetInactivityRemindersAsync_WhenEnabling_ShouldClearDate()
    {
        // Arrange
        var userId = "user123";
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.EnableInactivityRemindersAsync(userId, Arg.Any<DateTime>())
            .Returns(new UserSettings { UserId = userId, InactivityRemindersDisabledAt = null });
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.SetInactivityRemindersAsync(userId, enabled: true);

        // Assert
        Assert.True(result.Enabled);
        Assert.Null(result.DisabledAt);
        await settingsRepo.DidNotReceive().DisableInactivityRemindersAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task SetInactivityRemindersAsync_WhenEnablingWithoutSettings_ShouldReturnEnabledWithoutCreating()
    {
        // Arrange: sem documento de configurações, os lembretes já estão ativos
        var userId = "user123";
        var settingsRepo = Substitute.For<IUserSettingsRepository>();
        settingsRepo.EnableInactivityRemindersAsync(userId, Arg.Any<DateTime>()).Returns((UserSettings?)null);
        _unitOfWorkMock.UserSettings.Returns(settingsRepo);

        // Act
        var result = await _userSettingsService.SetInactivityRemindersAsync(userId, enabled: true);

        // Assert
        Assert.True(result.Enabled);
        Assert.Null(result.DisabledAt);
        await settingsRepo.DidNotReceive().AddAsync(Arg.Any<UserSettings>());
    }
}
