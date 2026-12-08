using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

public interface IUserSettingsService
{
    Task<UserSettings> GetSettingsAsync(string userId);
    Task<UserSettings> UpdateSettingsAsync(string userId, UserSettings settings);
    Task<UserSettings> GetOrCreateSettingsAsync(string userId);

    /// <summary>
    /// Ativa ou desativa os lembretes de ausência por e-mail (especificação 014). Desativar de novo
    /// mantém a data original; o aviso final de inatividade não depende desta preferência.
    /// </summary>
    Task<InactivityRemindersResponseDto> SetInactivityRemindersAsync(string userId, bool enabled);
}

public class UserSettingsService : IUserSettingsService
{
    private readonly IUnitOfWork _unitOfWork;

    public UserSettingsService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<UserSettings> GetSettingsAsync(string userId)
    {
        var settings = await _unitOfWork.UserSettings.GetAllAsync();
        var userSettings = settings.FirstOrDefault(s => s.UserId == userId);

        if (userSettings == null)
        {
            userSettings = await GetOrCreateSettingsAsync(userId);
        }

        return userSettings;
    }

    public async Task<UserSettings> GetOrCreateSettingsAsync(string userId)
    {
        var settings = await _unitOfWork.UserSettings.GetAllAsync();
        var userSettings = settings.FirstOrDefault(s => s.UserId == userId);

        if (userSettings == null)
        {
            userSettings = new UserSettings
            {
                UserId = userId,
                Currency = "BRL",
                DateFormat = "dd/MM/yyyy",
                MonthClosingDay = 1,
                Theme = "auto",
                PrimaryColor = "#667eea"
            };

            await _unitOfWork.UserSettings.AddAsync(userSettings);
            await _unitOfWork.SaveChangesAsync();
        }

        return userSettings;
    }

    public async Task<UserSettings> UpdateSettingsAsync(string userId, UserSettings settings)
    {
        var existingSettings = await GetSettingsAsync(userId);

        existingSettings.Currency = settings.Currency;
        existingSettings.DateFormat = settings.DateFormat;
        existingSettings.MonthClosingDay = settings.MonthClosingDay;
        existingSettings.DefaultBudget = settings.DefaultBudget;
        existingSettings.Theme = settings.Theme;
        existingSettings.PrimaryColor = settings.PrimaryColor;
        existingSettings.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.UserSettings.UpdateAsync(existingSettings);
        await _unitOfWork.SaveChangesAsync();

        return existingSettings;
    }

    public async Task<InactivityRemindersResponseDto> SetInactivityRemindersAsync(string userId, bool enabled)
    {
        var now = DateTime.UtcNow;
        var settings = enabled
            ? await _unitOfWork.UserSettings.EnableInactivityRemindersAsync(userId, now)
            : await _unitOfWork.UserSettings.DisableInactivityRemindersAsync(userId, now);

        return ToInactivityRemindersResponse(settings);
    }

    /// <summary>Preferência de lembretes; sem configurações, os lembretes estão ativos.</summary>
    public static InactivityRemindersResponseDto ToInactivityRemindersResponse(UserSettings? settings) => new()
    {
        Enabled = settings?.InactivityRemindersDisabledAt is null,
        DisabledAt = settings?.InactivityRemindersDisabledAt,
    };
}
